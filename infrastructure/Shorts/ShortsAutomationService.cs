using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector.EntityFrameworkCore;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure;

public sealed partial class ShortsAutomationService(
    VideoMakerDbContext db,
    ICommentProvider comments,
    IEmbeddingProvider embeddings,
    ICharacterService characters,
    IYouTubeService youTube,
    IVideoApiUsageTracker costTracker,
    IOptions<ShortsOptions> options,
    ILogger<ShortsAutomationService> logger,
    IOptions<EditorialQueueOptions>? editorialOptions = null,
    IOptions<SceneGenerationOptions>? sceneOptions = null,
    IOptions<LongFormGenerationOptions>? longFormOptions = null,
    IOptions<FfmpegOptions>? ffmpegOptions = null) : IShortsAutomationService
{
    private const int MaximumCommentErrorLength = 500;
    private readonly ShortsOptions _options = options.Value;
    private readonly EditorialQueueOptions _editorialOptions =
        editorialOptions?.Value ?? new EditorialQueueOptions();
    private readonly SceneGenerationOptions _sceneOptions =
        sceneOptions?.Value ?? new SceneGenerationOptions();
    private readonly LongFormGenerationOptions _longFormOptions =
        longFormOptions?.Value ?? new LongFormGenerationOptions();
    private readonly FfmpegOptions _ffmpegOptions =
        ffmpegOptions?.Value ?? new FfmpegOptions();

    public async Task<int> ImportCommentsAsync(
        CancellationToken cancellationToken)
    {
        var lastPublishedAt = await db.Comments
            .Where(item => item.Provider == comments.ProviderName)
            .MaxAsync(
                item => (DateTimeOffset?)item.PublishedAt,
                cancellationToken);
        var imported = await comments.FetchOwnChannelCommentsAsync(
            lastPublishedAt?.AddDays(-1),
            cancellationToken);
        if (imported.Count == 0)
        {
            return 0;
        }

        var externalIds = imported
            .Select(item => item.ExternalCommentId)
            .Distinct()
            .ToArray();
        var existing = await db.Comments
            .Where(item =>
                item.Provider == comments.ProviderName &&
                externalIds.Contains(item.ExternalCommentId))
            .Select(item => item.ExternalCommentId)
            .ToHashSetAsync(cancellationToken);
        var newComments = imported
            .Where(item => !existing.Contains(item.ExternalCommentId))
            .Select(item => new Comment
            {
                Provider = item.Provider,
                ExternalCommentId = item.ExternalCommentId,
                VideoExternalId = item.VideoExternalId,
                AuthorName = item.AuthorName,
                Text = item.Text,
                PublishedAt = item.PublishedAt,
                LikeCount = item.LikeCount,
                ReplyCount = item.ReplyCount,
                Url = item.Url
            })
            .ToArray();
        db.Comments.AddRange(newComments);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "{Count} comentários do YouTube foram importados.",
            newComments.Length);
        return newComments.Length;
    }

    public async Task<int> ProcessCommentsAsync(
        CancellationToken cancellationToken)
    {
        var pending = await db.Comments
            .Where(item => item.Status == CommentProcessingStatus.Imported)
            .OrderBy(item => item.PublishedAt)
            .Take(200)
            .ToListAsync(cancellationToken);
        var processed = 0;
        foreach (var comment in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rejection = GetRejectionReason(comment);
            if (rejection is not null)
            {
                comment.Status = CommentProcessingStatus.Rejected;
                comment.RejectionReason = rejection;
                comment.UpdatedAt = DateTimeOffset.UtcNow;
                processed++;
                continue;
            }

            try
            {
                await ProcessQuestionAsync(comment, cancellationToken);
                processed++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                comment.Status = CommentProcessingStatus.Error;
                comment.RejectionReason = Truncate(
                    UserMessage(exception),
                    MaximumCommentErrorLength);
                comment.UpdatedAt = DateTimeOffset.UtcNow;
                logger.LogError(
                    exception,
                    "Falha ao processar o comentário {CommentId}.",
                    comment.Id);
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return processed;
    }

    public async Task<int> QueueTopQuestionsAsync(
        CancellationToken cancellationToken)
    {
        var today = DateTimeOffset.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        var usedToday = await db.GeneratedVideos.CountAsync(
            item =>
                item.Source != ContentSource.EditorialQueue &&
                item.CreatedAt >= today &&
                item.CreatedAt < tomorrow &&
                item.Status != GeneratedVideoStatus.Failed,
            cancellationToken);
        var available = Math.Max(
            0,
            _options.MaxVideosPerDay - usedToday);
        if (available == 0)
        {
            return 0;
        }

        var clusters = await db.QuestionClusters
            .Include(item => item.Questions)
            .Where(item =>
                item.Status == QuestionClusterStatus.Ready &&
                item.Questions.Any(question =>
                    question.Source != ContentSource.EditorialQueue) &&
                !item.GeneratedVideos.Any())
            .OrderByDescending(item =>
                item.Questions.Any(question =>
                    question.Priority == ContentPriority.Mandatory))
            .ThenByDescending(item =>
                item.Questions.Any(question =>
                    question.Priority == ContentPriority.High))
            .ThenByDescending(item => item.Score)
            .ThenBy(item => item.CreatedAt)
            .Take(available)
            .ToListAsync(cancellationToken);
        foreach (var cluster in clusters)
        {
            AddToQueue(cluster, SelectPrimaryQuestion(cluster));
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "{Count} Shorts foram colocados na fila diária.",
            clusters.Count);
        return clusters.Count;
    }

    public async Task<int> QueueEditorialQuestionsAsync(
        CancellationToken cancellationToken)
    {
        if (!_editorialOptions.Enabled)
        {
            return 0;
        }

        var today = DateTimeOffset.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        var usedToday = await db.GeneratedVideos.CountAsync(
            item =>
                item.Source == ContentSource.EditorialQueue &&
                item.CreatedAt >= today &&
                item.CreatedAt < tomorrow &&
                item.Status != GeneratedVideoStatus.Failed,
            cancellationToken);
        var available = Math.Max(
            0,
            _editorialOptions.MaxPublicationsPerDay - usedToday);
        if (available == 0)
        {
            return 0;
        }

        var clusters = await db.QuestionClusters
            .Include(item => item.Questions)
            .Where(item =>
                item.Status == QuestionClusterStatus.Ready &&
                item.Questions.Any(question =>
                    question.Source == ContentSource.EditorialQueue &&
                    (question.TargetKind != ProjectKind.LongForm ||
                     _longFormOptions.Enabled)) &&
                !item.GeneratedVideos.Any())
            .OrderByDescending(item =>
                item.Questions.Any(question =>
                    question.Priority == ContentPriority.Mandatory))
            .ThenByDescending(item =>
                item.Questions.Any(question =>
                    question.Priority == ContentPriority.High))
            .ThenBy(item => item.CreatedAt)
            .Take(available)
            .ToListAsync(cancellationToken);
        foreach (var cluster in clusters)
        {
            var primary = cluster.Questions
                .Where(item =>
                    item.Source == ContentSource.EditorialQueue)
                .OrderByDescending(item => item.Priority)
                .ThenBy(item => item.CreatedAt)
                .First();
            AddToQueue(cluster, primary);
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "{Count} pergunta(s) da fila editorial foram reservadas hoje.",
            clusters.Count);
        return clusters.Count;
    }

    public async Task<bool> QueueQuestionAsync(
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await db.Questions
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.Questions)
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
            .SingleOrDefaultAsync(
                item => item.Id == questionId,
                cancellationToken)
            ?? throw new KeyNotFoundException("Pergunta não encontrada.");
        var today = DateTimeOffset.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        var isEditorial =
            question.Source == ContentSource.EditorialQueue;
        if (question.TargetKind == ProjectKind.LongForm &&
            !_longFormOptions.Enabled)
        {
            throw new InvalidOperationException(
                "A geração de vídeos longos está desativada.");
        }

        var dailyLimit = isEditorial
            ? _editorialOptions.MaxPublicationsPerDay
            : _options.MaxVideosPerDay;
        var usedToday = await db.GeneratedVideos.CountAsync(
            item =>
                (isEditorial
                    ? item.Source == ContentSource.EditorialQueue
                    : item.Source != ContentSource.EditorialQueue) &&
                item.CreatedAt >= today &&
                item.CreatedAt < tomorrow &&
                item.Status != GeneratedVideoStatus.Failed,
            cancellationToken);
        if (usedToday >= dailyLimit)
        {
            return false;
        }

        var cluster = question.Cluster
            ?? throw new InvalidOperationException(
                "A pergunta ainda não possui um agrupamento.");
        if (cluster.GeneratedVideos.Count > 0)
        {
            return false;
        }

        if (cluster.Status != QuestionClusterStatus.Ready ||
            question.Status is QuestionStatus.NeedsReview or
                QuestionStatus.Rejected or
                QuestionStatus.Failed)
        {
            throw new InvalidOperationException(
                "A pergunta ainda não está aprovada para geração.");
        }

        AddToQueue(cluster, question);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "Pergunta {QuestionId} adicionada manualmente à fila no formato {Kind}.",
            questionId,
            question.TargetKind);
        return true;
    }

    public async Task<int> AdvanceJobsAsync(
        CancellationToken cancellationToken)
    {
        var advanced = await CreateProjectForNextJobAsync(
            cancellationToken);
        advanced += await SynchronizeProjectsAsync(cancellationToken);
        return advanced;
    }

    public async Task<ShortsCycleResult> RunCycleAsync(
        CancellationToken cancellationToken)
    {
        var canImportComments =
            !comments.ProviderName.Equals(
                "YouTube",
                StringComparison.OrdinalIgnoreCase) ||
            await youTube.HasCommentsPermissionAsync(cancellationToken);
        var imported = canImportComments
            ? await ContinueAfterFailureAsync(
                "importação de comentários",
                ImportCommentsAsync,
                cancellationToken)
            : 0;
        if (!canImportComments)
        {
            logger.LogDebug(
                "Importação automática de comentários pausada até a conta do YouTube conceder a permissão específica.");
        }
        var questions = await ContinueAfterFailureAsync(
            "análise de perguntas",
            ProcessCommentsAsync,
            cancellationToken);
        var queued = await ContinueAfterFailureAsync(
            "seleção diária",
            QueueTopQuestionsAsync,
            cancellationToken);
        var advanced = await ContinueAfterFailureAsync(
            "avanço do pipeline",
            AdvanceJobsAsync,
            cancellationToken);
        return new ShortsCycleResult(
            imported,
            questions,
            queued,
            advanced);
    }

    private async Task<int> ContinueAfterFailureAsync(
        string step,
        Func<CancellationToken, Task<int>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            return await operation(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "A etapa {Step} do ciclo de Shorts falhou; as demais etapas continuarão.",
                step);
            return 0;
        }
    }

    private async Task ProcessQuestionAsync(
        Comment comment,
        CancellationToken cancellationToken)
    {
        var questionText = CleanQuestionText(comment.Text);
        var normalized = Normalize(questionText);
        var embeddingResult = await embeddings.GenerateAsync(
            questionText,
            cancellationToken);
        var nearest = await FindNearestAsync(
            embeddingResult.Provider,
            embeddingResult.Model,
            embeddingResult.Values,
            cancellationToken);
        var isDuplicate = nearest is not null &&
                          nearest.Similarity >=
                          _options.SimilarityThreshold;
        QuestionCluster cluster;
        Question? duplicateOf = null;
        if (isDuplicate)
        {
            duplicateOf = await db.Questions
                .Include(item => item.Cluster)
                .SingleAsync(
                    item => item.Id == nearest!.QuestionId,
                    cancellationToken);
            cluster = duplicateOf.Cluster
                ?? throw new InvalidOperationException(
                    "A pergunta semelhante não possui agrupamento.");
        }
        else
        {
            cluster = new QuestionCluster
            {
                ConsolidatedQuestion = questionText,
                PeopleCount = 0,
                NoveltyScore = 1
            };
            db.QuestionClusters.Add(cluster);
        }

        var question = new Question
        {
            Cluster = cluster,
            DuplicateOfQuestion = duplicateOf,
            Source = ContentSource.YouTubeComment,
            RawInput = questionText,
            Text = questionText,
            NormalizedText = normalized,
            Status = isDuplicate
                ? QuestionStatus.Duplicate
                : QuestionStatus.Unique,
            DuplicateSimilarity = isDuplicate
                ? nearest!.Similarity
                : null,
            RelevanceScore = CalculateRelevance(questionText),
            GeneralInterestScore = CalculateGeneralInterest(questionText)
        };
        question.Embedding = new Embedding
        {
            Question = question,
            Provider = embeddingResult.Provider,
            Model = embeddingResult.Model,
            Dimensions = embeddingResult.Values.Memory.Length,
            Values = embeddingResult.Values,
            InputTokens = embeddingResult.InputTokens,
            EstimatedCost = embeddingResult.EstimatedCost
        };
        db.Questions.Add(question);
        comment.Question = question;
        comment.Status = CommentProcessingStatus.Processed;
        comment.RejectionReason = null;
        comment.UpdatedAt = DateTimeOffset.UtcNow;

        cluster.PeopleCount++;
        cluster.TotalLikes += comment.LikeCount;
        cluster.TotalReplies += comment.ReplyCount;
        cluster.RelevanceScore =
            ((cluster.RelevanceScore * (cluster.PeopleCount - 1)) +
             question.RelevanceScore) / cluster.PeopleCount;
        cluster.GeneralInterestScore =
            ((cluster.GeneralInterestScore * (cluster.PeopleCount - 1)) +
             question.GeneralInterestScore) / cluster.PeopleCount;
        cluster.Score = CalculateClusterScore(cluster);
        cluster.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<int> CreateProjectForNextJobAsync(
        CancellationToken cancellationToken)
    {
        var job = await db.VideoGenerationJobs
            .Include(item => item.GeneratedVideo)
                .ThenInclude(item => item.QuestionCluster)
                    .ThenInclude(item => item.Questions)
                        .ThenInclude(item => item.Comments)
            .Where(item =>
                item.Status == JobStatus.Pending &&
                (item.AvailableAt == null ||
                 item.AvailableAt <= DateTimeOffset.UtcNow))
            .OrderByDescending(item =>
                item.GeneratedVideo.QuestionCluster.Questions.Any(
                    question =>
                        question.Priority == ContentPriority.Mandatory))
            .ThenByDescending(item =>
                item.GeneratedVideo.QuestionCluster.Questions.Any(
                    question =>
                        question.Priority == ContentPriority.High))
            .ThenBy(item => item.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            return 0;
        }

        job.Status = JobStatus.Running;
        job.Attempts++;
        job.StartedAt = DateTimeOffset.UtcNow;
        job.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            var video = job.GeneratedVideo;
            var cluster = video.QuestionCluster;
            var primaryQuestion = SelectPrimaryQuestion(
                cluster,
                video.Source,
                video.Kind);
            var character = await characters.ResolveAsync(
                primaryQuestion.CharacterId,
                cancellationToken);
            var related = cluster.Questions
                .SelectMany(item => item.Comments)
                .Select(item => CleanQuestionText(item.Text))
                .Where(item => item.Length > 0)
                .Distinct()
                .Take(12)
                .ToArray();
            var project = new VideoProject
            {
                CharacterId = character.Id,
                CharacterName = character.Name,
                CharacterSystemPrompt = character.SystemPrompt,
                VoiceProvider = character.VoiceProvider,
                VoiceId = character.VoiceId,
                Kind = video.Kind,
                Title = Truncate(
                    primaryQuestion.ProvisionalTitle ??
                    cluster.ConsolidatedQuestion,
                    160),
                OriginalQuestion = cluster.ConsolidatedQuestion,
                GenerationNotes = BuildGenerationNotes(
                    primaryQuestion,
                    cluster,
                    related),
                Status = ProjectStatus.Generating,
                ProgressPercent = 2
            };
            ApplyProjectProfile(project, primaryQuestion);
            if (primaryQuestion.Source != ContentSource.YouTubeComment &&
                !string.IsNullOrWhiteSpace(
                    primaryQuestion.NormalizationProvider) &&
                !string.IsNullOrWhiteSpace(
                    primaryQuestion.NormalizationModel))
            {
                project.ApiUsages.Add(
                    CreateNormalizationUsage(project.Id, primaryQuestion));
            }

            project.Jobs.Add(new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.GenerateDraft
            });
            db.Projects.Add(project);
            video.Project = project;
            video.Status = GeneratedVideoStatus.Generating;
            video.StartedAt = DateTimeOffset.UtcNow;
            video.UpdatedAt = DateTimeOffset.UtcNow;
            cluster.Status = QuestionClusterStatus.Processing;
            cluster.UpdatedAt = DateTimeOffset.UtcNow;
            job.Status = JobStatus.Completed;
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return 1;
        }
        catch (Exception exception)
        {
            job.Status = JobStatus.Failed;
            job.Error = UserMessage(exception);
            job.CompletedAt = DateTimeOffset.UtcNow;
            job.UpdatedAt = DateTimeOffset.UtcNow;
            job.GeneratedVideo.Status = GeneratedVideoStatus.Failed;
            job.GeneratedVideo.Error = job.Error;
            job.GeneratedVideo.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<int> SynchronizeProjectsAsync(
        CancellationToken cancellationToken)
    {
        var today = DateTimeOffset.UtcNow.Date;
        var tomorrow = today.AddDays(1);
        var editorialPublicationReservations =
            await db.GeneratedVideos.CountAsync(
                item =>
                    item.Source == ContentSource.EditorialQueue &&
                    (item.PublishedAt >= today &&
                     item.PublishedAt < tomorrow ||
                     item.Project != null &&
                     item.Project.Jobs.Any(job =>
                         job.Type == JobType.UploadYouTube &&
                         job.CreatedAt >= today &&
                         job.CreatedAt < tomorrow &&
                         job.Status != JobStatus.Failed)),
                cancellationToken);
        var editorialPublicationSlots = Math.Max(
            0,
            _editorialOptions.MaxPublicationsPerDay -
            editorialPublicationReservations);
        var items = await db.GeneratedVideos
            .Include(item => item.Project)
                .ThenInclude(item => item!.Scenes)
                    .ThenInclude(item => item.Assets)
            .Include(item => item.Project)
                .ThenInclude(item => item!.Jobs)
            .Include(item => item.QuestionCluster)
                .ThenInclude(item => item.Questions)
                    .ThenInclude(item => item.Embedding)
            .Include(item => item.Publications)
            .Where(item =>
                item.ProjectId != null &&
                item.Status != GeneratedVideoStatus.Published)
            .ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var video in items)
        {
            var project = video.Project!;
            if (project.Jobs.Any(item =>
                    item.Status is JobStatus.Pending or
                        JobStatus.Running))
            {
                continue;
            }

            if (project.Status == ProjectStatus.Error)
            {
                if (video.Status != GeneratedVideoStatus.Failed ||
                    video.Error != project.LastError)
                {
                    video.Status = GeneratedVideoStatus.Failed;
                    video.Error = project.LastError;
                    video.CompletedAt = DateTimeOffset.UtcNow;
                    video.QuestionCluster.Status =
                        QuestionClusterStatus.Failed;
                    changed++;
                }
                continue;
            }

            if (video.Status == GeneratedVideoStatus.Failed)
            {
                video.Status = project.Status switch
                {
                    ProjectStatus.Rendering =>
                        GeneratedVideoStatus.Rendering,
                    ProjectStatus.Publishing =>
                        GeneratedVideoStatus.Publishing,
                    ProjectStatus.Completed =>
                        GeneratedVideoStatus.ReadyToPublish,
                    _ =>
                        GeneratedVideoStatus.Generating
                };
                video.Error = null;
                video.CompletedAt = null;
                video.QuestionCluster.Status =
                    QuestionClusterStatus.Processing;
                changed++;
            }

            if (project.Status == ProjectStatus.WaitingApproval &&
                RenderReadiness.FindIssue(
                    project.Scenes,
                    project.BurnSubtitles) is null &&
                !HasActiveJob(project, JobType.Render))
            {
                var renderJob = new ProjectJob
                {
                    ProjectId = project.Id,
                    Type = JobType.Render
                };
                db.Jobs.Add(renderJob);
                project.Jobs.Add(renderJob);
                project.Status = ProjectStatus.Rendering;
                video.Status = GeneratedVideoStatus.Rendering;
                changed++;
                continue;
            }

            if (project.Status == ProjectStatus.Completed &&
                !string.IsNullOrWhiteSpace(project.FinalVideoPath) &&
                string.IsNullOrWhiteSpace(project.YouTubeVideoId))
            {
                video.Status = GeneratedVideoStatus.ReadyToPublish;
                var isEditorial =
                    video.Source == ContentSource.EditorialQueue;
                var autoPublish = isEditorial
                    ? _editorialOptions.AutoPublish
                    : _options.AutoPublish;
                var hasPublicationSlot =
                    !isEditorial || editorialPublicationSlots > 0;
                if (autoPublish &&
                    hasPublicationSlot &&
                    await youTube.IsConnectedAsync(cancellationToken) &&
                    await youTube.HasUploadPermissionAsync(cancellationToken) &&
                    !HasActiveJob(project, JobType.UploadYouTube))
                {
                    var uploadJob = new ProjectJob
                    {
                        ProjectId = project.Id,
                        Type = JobType.UploadYouTube
                    };
                    db.Jobs.Add(uploadJob);
                    project.Jobs.Add(uploadJob);
                    project.Status = ProjectStatus.Publishing;
                    video.Status = GeneratedVideoStatus.Publishing;
                    if (isEditorial)
                    {
                        editorialPublicationSlots--;
                    }
                }

                changed++;
                continue;
            }

            if (!string.IsNullOrWhiteSpace(project.YouTubeVideoId) &&
                !video.Publications.Any(item =>
                    item.Provider == "YouTube" &&
                    item.ExternalVideoId == project.YouTubeVideoId))
            {
                var now = project.YouTubeUploadedAt ?? DateTimeOffset.UtcNow;
                video.YouTubeVideoId = project.YouTubeVideoId;
                video.YouTubeUrl = project.YouTubeUrl;
                video.PublishedAt = now;
                video.CompletedAt = now;
                video.ProcessingSeconds = video.StartedAt.HasValue
                    ? Math.Max(
                        0,
                        (int)(now - video.StartedAt.Value).TotalSeconds)
                    : null;
                var usage = await costTracker.GetVideoSummaryAsync(
                    project.Id,
                    cancellationToken);
                var embeddingCost = video.QuestionCluster.Questions
                    .Select(item => item.Embedding?.EstimatedCost ?? 0)
                    .Sum();
                video.EstimatedCost =
                    usage.EstimatedCost + embeddingCost;
                video.Status = GeneratedVideoStatus.Published;
                video.Error = null;
                var publication = new Publication
                {
                    GeneratedVideoId = video.Id,
                    ExternalVideoId = project.YouTubeVideoId,
                    Url = project.YouTubeUrl ?? "",
                    PublishedAt = now
                };
                db.Publications.Add(publication);
                video.Publications.Add(publication);
                video.QuestionCluster.Status =
                    QuestionClusterStatus.Published;
                foreach (var question in video.QuestionCluster.Questions)
                {
                    question.Status = QuestionStatus.Answered;
                    question.UpdatedAt = DateTimeOffset.UtcNow;
                }

                changed++;
            }
        }

        if (changed > 0)
        {
            var now = DateTimeOffset.UtcNow;
            foreach (var video in items.Where(item =>
                         db.Entry(item).State != EntityState.Unchanged))
            {
                video.UpdatedAt = now;
                video.QuestionCluster.UpdatedAt = now;
            }

            try
            {
                await db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException exception)
            {
                foreach (var entry in exception.Entries)
                {
                    logger.LogError(
                        "Conflito ao sincronizar Shorts em {Entity}, estado {State}, chave {Key}.",
                        entry.Metadata.ClrType.Name,
                        entry.State,
                        string.Join(
                            ", ",
                            entry.Properties
                                .Where(property => property.Metadata.IsPrimaryKey())
                                .Select(property =>
                                    $"{property.Metadata.Name}={property.CurrentValue}")));
                }

                throw;
            }
        }

        return changed;
    }

    private string? GetRejectionReason(Comment comment)
    {
        if (!HasRequiredHashtag(comment.Text))
        {
            return $"Use a hashtag {_options.RequiredHashtag.Trim()} " +
                   "para enviar uma pergunta.";
        }

        var text = CleanQuestionText(comment.Text);
        if (comment.LikeCount < _options.MinimumLikes)
        {
            return "Abaixo da quantidade mínima de likes.";
        }

        if (text.Length < _options.MinimumCommentLength)
        {
            return "Comentário muito curto.";
        }

        if (!text.Any(char.IsLetter))
        {
            return "Comentário sem texto útil.";
        }

        var normalized = Normalize(text);
        if (_options.BlockedTerms.Any(term =>
                normalized.Contains(
                    Normalize(term),
                    StringComparison.Ordinal)))
        {
            return "Linguagem bloqueada.";
        }

        if (UrlRegex().IsMatch(text) ||
            AdvertisingRegex().IsMatch(normalized) ||
            RepeatedCharactersRegex().IsMatch(text))
        {
            return "Spam ou propaganda.";
        }

        if (!LooksLikeQuestion(normalized, text))
        {
            return "Não foi detectada uma pergunta.";
        }

        if (IsContextDependentQuestion(normalized))
        {
            return "Pergunta vaga: informe claramente o assunto, sem " +
                   "depender do contexto do vídeo.";
        }

        return null;
    }

    private bool HasRequiredHashtag(string text)
    {
        var hashtag = _options.RequiredHashtag.Trim();
        return hashtag.Length == 0 ||
               CommentHashtagRegex().Matches(text)
                   .Any(match =>
                       Normalize(match.Value) == Normalize(hashtag));
    }

    private string CleanQuestionText(string text)
    {
        var hashtag = _options.RequiredHashtag.Trim();
        var withoutHashtag = hashtag.Length == 0
            ? text
            : CommentHashtagRegex().Replace(
                text,
                match => Normalize(match.Value) == Normalize(hashtag)
                    ? " "
                    : match.Value);
        return WhitespaceRegex()
            .Replace(withoutHashtag, " ")
            .Trim(' ', '-', '–', '—', '|', ':', ';');
    }

    private static bool IsContextDependentQuestion(string normalized) =>
        ContextReferenceRegex().IsMatch(normalized) ||
        VagueQuestionRegex().IsMatch(normalized) ||
        VagueAiAuthorshipRegex().IsMatch(normalized);

    private async Task<NearestQuestion?> FindNearestAsync(
        string provider,
        string model,
        Pgvector.Vector vector,
        CancellationToken cancellationToken)
    {
        var dimensions = vector.Memory.Length;
        if (db.Database.ProviderName?.Contains(
                "InMemory",
                StringComparison.Ordinal) == true)
        {
            var candidates = await db.Embeddings
                .AsNoTracking()
                .Where(item =>
                    item.Dimensions == dimensions &&
                    item.Provider == provider &&
                    item.Model == model)
                .ToListAsync(cancellationToken);
            return candidates
                .Select(item => new NearestQuestion(
                    item.QuestionId,
                    CosineSimilarity(item.Values, vector)))
                .OrderByDescending(item => item.Similarity)
                .FirstOrDefault();
        }

        var nearest = await db.Embeddings
            .AsNoTracking()
            .Where(item =>
                item.Dimensions == dimensions &&
                item.Provider == provider &&
                item.Model == model)
            .OrderBy(item => item.Values.CosineDistance(vector))
            .Select(item => new
            {
                item.QuestionId,
                Distance = item.Values.CosineDistance(vector)
            })
            .FirstOrDefaultAsync(cancellationToken);
        return nearest is null
            ? null
            : new NearestQuestion(
                nearest.QuestionId,
                1 - nearest.Distance);
    }

    private static double CosineSimilarity(
        Pgvector.Vector left,
        Pgvector.Vector right)
    {
        var a = left.Memory.Span;
        var b = right.Memory.Span;
        var count = Math.Min(a.Length, b.Length);
        double dot = 0;
        double magnitudeA = 0;
        double magnitudeB = 0;
        for (var index = 0; index < count; index++)
        {
            dot += a[index] * b[index];
            magnitudeA += a[index] * a[index];
            magnitudeB += b[index] * b[index];
        }

        return magnitudeA <= 0 || magnitudeB <= 0
            ? 0
            : dot / Math.Sqrt(magnitudeA * magnitudeB);
    }

    private static bool LooksLikeQuestion(
        string normalized,
        string original)
    {
        if (original.Contains('?'))
        {
            return true;
        }

        string[] starters =
        [
            "como ",
            "por que ",
            "porque ",
            "qual ",
            "quais ",
            "quando ",
            "onde ",
            "quem ",
            "o que ",
            "sera que ",
            "tem como ",
            "e verdade "
        ];
        return starters.Any(normalized.StartsWith);
    }

    private static double CalculateRelevance(string text) =>
        Math.Clamp(0.55 + Math.Min(text.Length, 180) / 600d, 0, 1);

    private static double CalculateGeneralInterest(string text)
    {
        var words = Normalize(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Length;
        return Math.Clamp(0.5 + Math.Min(words, 24) / 48d, 0, 1);
    }

    private static double CalculateClusterScore(
        QuestionCluster cluster) =>
        Math.Round(
            cluster.PeopleCount * 20 +
            Math.Log10(cluster.TotalLikes + 1) * 12 +
            cluster.TotalReplies * 3 +
            cluster.NoveltyScore * 15 +
            cluster.RelevanceScore * 20 +
            cluster.GeneralInterestScore * 15,
            2);

    private static bool HasActiveJob(
        VideoProject project,
        JobType type) =>
        project.Jobs.Any(item =>
            item.Type == type &&
            item.Status is JobStatus.Pending or JobStatus.Running);

    private void AddToQueue(
        QuestionCluster cluster,
        Question primaryQuestion)
    {
        var isShort = primaryQuestion.TargetKind ==
                      ProjectKind.YouTubeShort;
        var video = new GeneratedVideo
        {
            QuestionClusterId = cluster.Id,
            Source = primaryQuestion.Source,
            Kind = primaryQuestion.TargetKind,
            Status = GeneratedVideoStatus.Queued,
            TextModel = primaryQuestion.TargetKind == ProjectKind.LongForm
                ? _longFormOptions.TextModel
                : isShort
                    ? _options.TextModel
                    : "",
            EmbeddingModel = _options.Embedding.Model,
            VoiceModel = _options.VoiceModel,
            VideoModel = isShort
                ? _options.VideoModel
                : "stock-video"
        };
        video.Jobs.Add(new VideoGenerationJob
        {
            GeneratedVideoId = video.Id
        });
        db.GeneratedVideos.Add(video);
        cluster.Status = QuestionClusterStatus.Queued;
        cluster.UpdatedAt = DateTimeOffset.UtcNow;
        foreach (var question in cluster.Questions)
        {
            question.Status = QuestionStatus.Selected;
            question.UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    private static Question SelectPrimaryQuestion(
        QuestionCluster cluster) =>
        cluster.Questions
            .OrderByDescending(item => item.Priority)
            .ThenByDescending(item =>
                item.Source == ContentSource.EditorialQueue)
            .ThenByDescending(item =>
                item.Source == ContentSource.Manual)
            .ThenBy(item => item.CreatedAt)
            .First();

    private static Question SelectPrimaryQuestion(
        QuestionCluster cluster,
        ContentSource source,
        ProjectKind kind) =>
        cluster.Questions
            .Where(item =>
                item.Source == source &&
                item.TargetKind == kind)
            .OrderByDescending(item => item.Priority)
            .ThenBy(item => item.CreatedAt)
            .FirstOrDefault() ??
        SelectPrimaryQuestion(cluster);

    private void ApplyProjectProfile(
        VideoProject project,
        Question primaryQuestion)
    {
        project.AspectRatio = project.Kind == ProjectKind.YouTubeShort
            ? _options.AspectRatio
            : "16:9";
        project.OutputWidth = project.Kind == ProjectKind.YouTubeShort
            ? _options.Width
            : _ffmpegOptions.Width;
        project.OutputHeight = project.Kind == ProjectKind.YouTubeShort
            ? _options.Height
            : _ffmpegOptions.Height;
        project.BurnSubtitles = project.Kind == ProjectKind.YouTubeShort &&
                                _options.BurnSubtitles;
        project.SpeechModel = _options.VoiceModel;
        project.VideoModel = project.Kind == ProjectKind.YouTubeShort
            ? _options.VideoModel
            : "stock-video";

        if (project.Kind == ProjectKind.LongForm)
        {
            project.TextModel = _longFormOptions.TextModel;
            project.MinSceneDurationSeconds =
                _longFormOptions.MinSceneDurationSeconds;
            project.MaxSceneDurationSeconds =
                _longFormOptions.MaxSceneDurationSeconds;
            project.DesiredDurationSeconds = null;
            project.TargetSceneCount = null;
            return;
        }

        if (project.Kind == ProjectKind.YouTubeShort)
        {
            project.DesiredDurationSeconds =
                SceneDurationPlanner.ClampDesiredDuration(
                    primaryQuestion.SuggestedDurationSeconds ??
                    _options.DesiredDurationSeconds,
                    _options.TargetSceneCount,
                    _options.MinSceneDurationSeconds,
                    _options.MaxSceneDurationSeconds);
            project.TargetSceneCount = _options.TargetSceneCount;
            project.MinSceneDurationSeconds =
                _options.MinSceneDurationSeconds;
            project.MaxSceneDurationSeconds =
                _options.MaxSceneDurationSeconds;
            project.TextModel = _options.TextModel;
            return;
        }

        project.DesiredDurationSeconds =
            _sceneOptions.DesiredProjectDurationSeconds;
        project.TargetSceneCount = _sceneOptions.TargetSceneCount;
        project.MinSceneDurationSeconds =
            _sceneOptions.MinSceneDurationSeconds;
        project.MaxSceneDurationSeconds =
            _sceneOptions.MaxSceneDurationSeconds;
    }

    private static VideoApiUsage CreateNormalizationUsage(
        Guid projectId,
        Question question)
    {
        var startedAt = question.CreatedAt;
        var completedAt = question.NormalizationProcessingMilliseconds
            is > 0
            ? startedAt.AddMilliseconds(
                question.NormalizationProcessingMilliseconds.Value)
            : question.UpdatedAt;
        return new VideoApiUsage
        {
            VideoId = projectId,
            Provider = question.NormalizationProvider!,
            Operation = ApiOperations.NormalizeContentIdea,
            Model = question.NormalizationModel!,
            IdempotencyKey = $"manual-content-idea:{question.Id:N}",
            Status = ApiUsageStatus.Completed,
            CostStatus = question.NormalizationEstimatedCost > 0
                ? ApiCostStatus.Estimated
                : ApiCostStatus.Unknown,
            InputTokens = question.NormalizationInputTokens,
            OutputTokens = question.NormalizationOutputTokens,
            EstimatedCost = question.NormalizationEstimatedCost > 0
                ? question.NormalizationEstimatedCost
                : null,
            MarginalCost = question.NormalizationEstimatedCost > 0
                ? question.NormalizationEstimatedCost
                : null,
            AllocatedCost = question.NormalizationEstimatedCost > 0
                ? question.NormalizationEstimatedCost
                : null,
            RawUsageJson =
                """{"source":"manual_content_idea","captured_before_project":true}""",
            StartedAt = startedAt,
            CompletedAt = completedAt,
            CreatedAt = startedAt,
            UpdatedAt = completedAt
        };
    }

    private string BuildGenerationNotes(
        Question primaryQuestion,
        QuestionCluster cluster,
        IReadOnlyCollection<string> related)
    {
        if (primaryQuestion.Source != ContentSource.YouTubeComment)
        {
            var points = string.IsNullOrWhiteSpace(
                primaryQuestion.MainPointsJson)
                ? "não informados"
                : primaryQuestion.MainPointsJson;
            var alternative = primaryQuestion.HasDifferentApproach
                ? "Esta abordagem foi escolhida para não repetir um vídeo semelhante. "
                : "";
            return
                "Origem: ideia inserida manualmente pelo administrador. " +
                "Não mencione comentários, inscritos ou um autor da pergunta. " +
                "Comece diretamente pelo gancho e não invente uma origem para a ideia. " +
                $"{alternative}" +
                $"Abordagem definida: {primaryQuestion.Approach}. " +
                $"Gancho sugerido: {primaryQuestion.Hook}. " +
                $"Pontos principais: {points}.";
        }

        var commentsText = related.Count == 0
            ? "nenhum comentário adicional"
            : string.Join(" | ", related);
        var callToAction = string.IsNullOrWhiteSpace(
            _options.RequiredHashtag)
            ? "\"Tem alguma pergunta? Deixe aqui nos comentários que ela " +
              "pode aparecer no próximo vídeo.\""
            : $"\"Tem alguma pergunta? Deixe nos comentários com " +
              $"{_options.RequiredHashtag.Trim()}. Ela pode aparecer no " +
              "próximo vídeo.\"";
        return
            $"Esta pergunta representa {cluster.PeopleCount} pessoa(s). " +
            $"Comentários relacionados: {commentsText}. " +
            "Crie um Short objetivo com gancho forte já na primeira frase. " +
            $"Ao final, inclua naturalmente este CTA: {callToAction}";
    }

    private static string Normalize(string value)
    {
        var decomposed = value.Trim().ToLowerInvariant()
            .Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) !=
                UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.IsLetterOrDigit(character) ||
                               char.IsWhiteSpace(character)
                    ? character
                    : ' ');
            }
        }

        var normalized =
            WhitespaceRegex().Replace(builder.ToString(), " ").Trim();
        return normalized.Length <= 700
            ? normalized
            : normalized[..700].TrimEnd();
    }

    private static string Truncate(string value, int length) =>
        value.Length <= length
            ? value
            : value[..length].TrimEnd();

    private static string UserMessage(Exception exception) =>
        exception is ProviderException provider
            ? provider.UserMessage
            : exception.Message.Length <= 1_000
                ? exception.Message
                : exception.Message[..1_000];

    private sealed record NearestQuestion(
        Guid QuestionId,
        double Similarity);

    [GeneratedRegex(@"https?://|www\.", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(
        @"whatsapp|telegram|pix|crypto|inscreva.se no meu canal|promo[cç][aã]o|desconto")]
    private static partial Regex AdvertisingRegex();

    [GeneratedRegex(@"(.)\1{7,}")]
    private static partial Regex RepeatedCharactersRegex();

    [GeneratedRegex(@"(?<![\p{L}\p{N}_])#[\p{L}\p{N}_]+")]
    private static partial Regex CommentHashtagRegex();

    [GeneratedRegex(
        @"^(isso|isto|aquilo|esse|essa|esses|essas|ele|ela|eles|elas)\b")]
    private static partial Regex ContextReferenceRegex();

    [GeneratedRegex(
        @"^(sera que )?(e|foi|era|sao|eram|parece|aconteceu|funciona|" +
        @"pode|pode ser|tem|existe)( (realmente )?(ia|" +
        @"inteligencia artificial|real|verdade|mesmo|possivel)" +
        @"( mesmo)?)?$")]
    private static partial Regex VagueQuestionRegex();

    [GeneratedRegex(
        @"^(sera que )?(e|foi|era) (feito|feita|criado|criada|gerado|" +
        @"gerada) por (ia|inteligencia artificial)( mesmo)?$")]
    private static partial Regex VagueAiAuthorshipRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

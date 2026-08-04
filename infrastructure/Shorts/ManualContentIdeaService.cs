using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pgvector;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure.Shorts;

public sealed partial class ManualContentIdeaService(
    VideoMakerDbContext db,
    IContentIdeaNormalizationProvider normalizer,
    IEmbeddingProvider embeddings,
    ICharacterService characters,
    IShortsAutomationService shorts,
    IOptions<ManualContentIdeasOptions> options,
    IOptions<ShortsOptions> shortsOptions,
    ILogger<ManualContentIdeaService> logger)
    : IManualContentIdeaService
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly ManualContentIdeasOptions _options = options.Value;
    private readonly ShortsOptions _shortsOptions = shortsOptions.Value;

    public async Task<ManualContentIdeaResult> CreateAsync(
        CreateManualContentIdeaRequest request,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            throw new InvalidOperationException(
                "A entrada manual de ideias está desativada.");
        }

        ValidateRequest(request);
        var rawInput = ValidateIdea(request.Idea);
        var existing = await db.Questions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.Source == request.Source &&
                    item.IdempotencyKey == request.IdempotencyKey,
                cancellationToken);
        if (existing is not null)
        {
            return new ManualContentIdeaResult(
                existing.Id,
                existing.Status,
                existing.Status == QuestionStatus.NeedsReview,
                existing.Status == QuestionStatus.Selected,
                "Esta ideia já foi recebida.");
        }

        if (request.RejectDuplicates)
        {
            var duplicate = await FindDirectDuplicateAsync(
                rawInput,
                cancellationToken);
            if (duplicate is not null)
            {
                return new ManualContentIdeaResult(
                    Guid.Empty,
                    QuestionStatus.Duplicate,
                    true,
                    false,
                    duplicate);
            }
        }

        var character = await characters.ResolveAsync(
            request.CharacterId,
            cancellationToken);
        var question = new Question
        {
            Source = request.Source,
            TargetKind = request.Kind,
            RawInput = rawInput,
            Text = rawInput,
            NormalizedText = Normalize(rawInput),
            CharacterId = character.Id,
            Priority = request.Priority,
            GenerateImmediately = request.GenerateNow,
            IdempotencyKey = request.IdempotencyKey,
            CreatedBy = string.IsNullOrWhiteSpace(request.CreatedBy)
                ? "administrador local"
                : request.CreatedBy.Trim(),
            Status = QuestionStatus.Analyzing
        };
        db.Questions.Add(question);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            db.Entry(question).State = EntityState.Detached;
            existing = await db.Questions
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item =>
                        item.Source == request.Source &&
                        item.IdempotencyKey == request.IdempotencyKey,
                    cancellationToken);
            if (existing is null)
            {
                throw;
            }

            return new ManualContentIdeaResult(
                existing.Id,
                existing.Status,
                existing.Status == QuestionStatus.NeedsReview,
                existing.Status == QuestionStatus.Selected,
                "Esta ideia já foi recebida.");
        }

        logger.LogInformation(
            "Ideia manual {QuestionId} criada por {Admin}: {RawInput}",
            question.Id,
            question.CreatedBy,
            question.RawInput);
        if (request.DeferAnalysis)
        {
            return Result(
                question,
                message:
                    "Pergunta cadastrada e aguardando análise de similaridade.");
        }

        var result = await AnalyzeAsync(
            question,
            alternative: false,
            cancellationToken);
        if (request.RejectDuplicates && result.HasDuplicates)
        {
            var duplicate = await db.Questions
                .AsNoTracking()
                .Where(item => item.Id == question.DuplicateOfQuestionId)
                .Select(item => item.Text)
                .SingleOrDefaultAsync(cancellationToken);
            await RemoveRejectedDuplicateAsync(
                question,
                cancellationToken);
            return new ManualContentIdeaResult(
                Guid.Empty,
                QuestionStatus.Duplicate,
                true,
                false,
                "Pergunta não adicionada porque é semelhante a: " +
                $"“{duplicate ?? "conteúdo já existente"}”.");
        }

        if (result.Status == QuestionStatus.Failed ||
            !request.GenerateNow ||
            result.HasDuplicates)
        {
            return result;
        }

        return await QueueAsync(
            question.Id,
            startImmediately: true,
            cancellationToken);
    }

    public async Task<ManualContentIdeaResult> UpdateAsync(
        Guid questionId,
        string idea,
        Guid? characterId,
        ContentPriority priority,
        ProjectKind kind,
        CancellationToken cancellationToken)
    {
        var question = await FindEditableAsync(questionId, cancellationToken);
        var character = await characters.ResolveAsync(
            characterId,
            cancellationToken);
        question.RawInput = ValidateIdea(idea);
        question.Text = question.RawInput;
        question.NormalizedText = Normalize(question.RawInput);
        question.CharacterId = character.Id;
        question.Priority = priority;
        question.TargetKind = kind;
        question.HasDifferentApproach = false;
        question.Status = QuestionStatus.Analyzing;
        question.ProcessingError = null;
        question.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return await AnalyzeAsync(
            question,
            alternative: false,
            cancellationToken);
    }

    public async Task<ManualContentIdeaResult> RetryAnalysisAsync(
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await FindEditableAsync(
            questionId,
            cancellationToken);
        if (question.Status is not QuestionStatus.Analyzing and
            not QuestionStatus.Failed)
        {
            throw new InvalidOperationException(
                "Esta ideia não está aguardando uma nova tentativa de análise.");
        }

        question.Status = QuestionStatus.Analyzing;
        question.ProcessingError = null;
        question.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return await AnalyzeAsync(
            question,
            alternative: false,
            cancellationToken);
    }

    public async Task<int> AnalyzePendingEditorialQuestionsAsync(
        int maximumCount,
        CancellationToken cancellationToken)
    {
        if (maximumCount <= 0)
        {
            return 0;
        }

        var questionIds = await db.Questions
            .AsNoTracking()
            .Where(item =>
                item.Source == ContentSource.EditorialQueue &&
                item.Status == QuestionStatus.Analyzing)
            .OrderByDescending(item =>
                item.Priority == ContentPriority.Mandatory)
            .ThenByDescending(item =>
                item.Priority == ContentPriority.High)
            .ThenBy(item => item.CreatedAt)
            .Select(item => item.Id)
            .Take(maximumCount)
            .ToListAsync(cancellationToken);
        var processed = 0;
        foreach (var questionId in questionIds)
        {
            var question = await FindEditableAsync(
                questionId,
                cancellationToken);
            var result = await AnalyzeAsync(
                question,
                alternative: false,
                cancellationToken);
            if (result.HasDuplicates)
            {
                question.Status = QuestionStatus.Duplicate;
                question.ProcessingError =
                    "Bloqueada porque já existe uma pergunta semanticamente semelhante.";
                if (question.Cluster is not null)
                {
                    question.Cluster.Status =
                        QuestionClusterStatus.Review;
                }

                question.UpdatedAt = DateTimeOffset.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
            }

            processed++;
        }

        return processed;
    }

    public async Task<ManualContentIdeaResult> ApproveAsync(
        Guid questionId,
        bool addDespiteDuplicate,
        CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.Status == QuestionStatus.NeedsReview &&
            !addDespiteDuplicate)
        {
            throw new InvalidOperationException(
                "Escolha como tratar o conteúdo semelhante antes de aprovar.");
        }

        if (question.Status is QuestionStatus.Rejected or
            QuestionStatus.Failed)
        {
            throw new InvalidOperationException(
                "Edite a ideia antes de aprová-la novamente.");
        }

        question.Status = QuestionStatus.Approved;
        question.ProcessingError = null;
        question.UpdatedAt = DateTimeOffset.UtcNow;
        if (question.Cluster is not null)
        {
            question.Cluster.Status = QuestionClusterStatus.Ready;
            question.Cluster.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result(question, message: addDespiteDuplicate
            ? "A ideia foi aprovada mesmo com conteúdo semelhante."
            : "Ideia aprovada.");
    }

    public async Task<ManualContentIdeaResult> ReplaceExistingAsync(
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.DuplicateOfQuestionId is null)
        {
            throw new InvalidOperationException(
                "A ideia não possui conteúdo semelhante para substituir.");
        }

        var existing = await db.Questions
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
            .SingleAsync(
                item => item.Id == question.DuplicateOfQuestionId,
                cancellationToken);
        if (existing.Cluster is null ||
            existing.Cluster.GeneratedVideos.Count > 0)
        {
            throw new InvalidOperationException(
                "O conteúdo semelhante já entrou em geração ou foi publicado. " +
                "Use outra abordagem ou adicione mesmo assim.");
        }

        var temporaryCluster = question.Cluster;
        question.Cluster = existing.Cluster;
        question.Status = QuestionStatus.Approved;
        question.UpdatedAt = DateTimeOffset.UtcNow;
        existing.Status = QuestionStatus.Duplicate;
        existing.UpdatedAt = DateTimeOffset.UtcNow;
        existing.Cluster.ConsolidatedQuestion = question.Text;
        existing.Cluster.Status = QuestionClusterStatus.Ready;
        existing.Cluster.UpdatedAt = DateTimeOffset.UtcNow;
        if (temporaryCluster is not null &&
            temporaryCluster.Id != existing.Cluster.Id)
        {
            db.QuestionClusters.Remove(temporaryCluster);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result(
            question,
            message: "A pergunta anterior foi substituída na fila.");
    }

    public async Task<ManualContentIdeaResult> RejectAsync(
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.Cluster?.GeneratedVideos.Count > 0)
        {
            throw new InvalidOperationException(
                "A ideia já entrou no pipeline e não pode mais ser rejeitada aqui.");
        }

        question.Status = QuestionStatus.Rejected;
        question.UpdatedAt = DateTimeOffset.UtcNow;
        if (question.Cluster is not null)
        {
            question.Cluster.Status = QuestionClusterStatus.Review;
            question.Cluster.UpdatedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result(question, message: "Ideia rejeitada.");
    }

    public async Task<ManualContentIdeaResult> QueueAsync(
        Guid questionId,
        bool startImmediately,
        CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.Status == QuestionStatus.NeedsReview)
        {
            throw new InvalidOperationException(
                "Resolva a duplicidade antes de iniciar a geração.");
        }

        if (question.Status is QuestionStatus.Rejected or
            QuestionStatus.Failed)
        {
            throw new InvalidOperationException(
                "A ideia precisa ser editada e aprovada antes de entrar na fila.");
        }

        if (question.Status is QuestionStatus.Unique or
            QuestionStatus.Draft)
        {
            question.Status = QuestionStatus.Approved;
            if (question.Cluster is not null)
            {
                question.Cluster.Status = QuestionClusterStatus.Ready;
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        var enqueued = await shorts.QueueQuestionAsync(
            questionId,
            cancellationToken);
        if (enqueued && startImmediately)
        {
            await shorts.AdvanceJobsAsync(cancellationToken);
        }

        await db.Entry(question).ReloadAsync(cancellationToken);
        return Result(
            question,
            enqueued,
            enqueued
                ? startImmediately
                    ? "A ideia entrou no pipeline de geração."
                    : "A ideia foi adicionada à fila."
                : "O limite diário está completo ou a ideia já está na fila.");
    }

    public async Task<ManualContentIdeaResult>
        GenerateAlternativeApproachAsync(
            Guid questionId,
            CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.DuplicateOfQuestionId is null)
        {
            throw new InvalidOperationException(
                "Não há conteúdo semelhante para usar como referência.");
        }

        return await AnalyzeAsync(
            question,
            alternative: true,
            cancellationToken);
    }

    public async Task<IReadOnlyList<ManualContentDuplicate>>
        GetDuplicatesAsync(
            Guid questionId,
            CancellationToken cancellationToken)
    {
        var current = await db.Embeddings
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.QuestionId == questionId,
                cancellationToken);
        if (current is null)
        {
            return [];
        }

        var candidates = await db.Embeddings
            .AsNoTracking()
            .Include(item => item.Question)
                .ThenInclude(item => item.Cluster)
                    .ThenInclude(item => item!.GeneratedVideos)
                        .ThenInclude(item => item.Publications)
            .Where(item =>
                item.QuestionId != questionId &&
                item.Provider == current.Provider &&
                item.Model == current.Model &&
                item.Dimensions == current.Dimensions)
            .ToListAsync(cancellationToken);
        return candidates
            .Select(item => new
            {
                item.Question,
                Similarity = CosineSimilarity(current.Values, item.Values)
            })
            .Where(item =>
                item.Similarity >= _options.DuplicateSimilarityThreshold)
            .OrderByDescending(item => item.Similarity)
            .Take(5)
            .Select(item => new ManualContentDuplicate(
                item.Question.Id,
                item.Question.Text,
                item.Question.Source,
                item.Question.Status,
                item.Similarity,
                item.Question.Cluster?.GeneratedVideos
                    .SelectMany(video => video.Publications)
                    .Where(publication =>
                        publication.Status == PublicationStatus.Published)
                    .OrderByDescending(publication =>
                        publication.PublishedAt)
                    .Select(publication => publication.Url)
                    .FirstOrDefault(),
                item.Question.Approach))
            .ToArray();
    }

    private async Task<ManualContentIdeaResult> AnalyzeAsync(
        Question question,
        bool alternative,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            Question? existing = null;
            if (alternative && question.DuplicateOfQuestionId.HasValue)
            {
                existing = await db.Questions
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        item => item.Id == question.DuplicateOfQuestionId,
                        cancellationToken);
            }

            var normalization = await normalizer.NormalizeAsync(
                new ContentIdeaNormalizationRequest(
                    question.RawInput,
                    existing?.Text,
                    existing?.Approach,
                    alternative),
                cancellationToken);
            ApplyBrief(question, normalization);
            question.NormalizationEstimatedCost =
                await CalculateNormalizationCostAsync(
                    normalization,
                    cancellationToken);
            var embedding = await embeddings.GenerateAsync(
                BuildEmbeddingText(question),
                cancellationToken);
            var matches = await FindMatchesAsync(
                question.Id,
                embedding,
                cancellationToken);
            var nearest = matches.FirstOrDefault();
            var embeddingIsNew = await ReplaceEmbeddingAsync(
                question,
                embedding,
                cancellationToken);
            EnsureIndependentCluster(question);
            question.DuplicateOfQuestionId = nearest?.QuestionId;
            question.DuplicateSimilarity = nearest?.Similarity;
            question.HasDifferentApproach = alternative;
            var hasBlockingDuplicate =
                nearest is not null &&
                !alternative;
            question.Status = hasBlockingDuplicate
                ? QuestionStatus.NeedsReview
                : _options.AutoApprove || alternative
                    ? QuestionStatus.Approved
                    : QuestionStatus.Unique;
            question.Cluster!.Status =
                question.Status == QuestionStatus.Approved
                    ? QuestionClusterStatus.Ready
                    : QuestionClusterStatus.Review;
            question.ProcessingError = null;
            question.NormalizationProcessingMilliseconds =
                stopwatch.ElapsedMilliseconds;
            question.UpdatedAt = DateTimeOffset.UtcNow;
            question.Cluster.UpdatedAt = DateTimeOffset.UtcNow;
            db.Entry(question).State = EntityState.Modified;
            db.Entry(question.Embedding!).State = embeddingIsNew
                ? EntityState.Added
                : EntityState.Modified;
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation(
                "Ideia manual {QuestionId} analisada por {Provider}/{Model} " +
                "em {ElapsedMs} ms; {MatchCount} similaridade(s) encontrada(s).",
                question.Id,
                normalization.Provider,
                normalization.Model,
                stopwatch.ElapsedMilliseconds,
                matches.Count);
            return Result(
                question,
                message: hasBlockingDuplicate
                    ? "Encontramos conteúdo semelhante. Escolha como continuar."
                    : "A ideia foi analisada e está pronta.");
        }
        catch (OperationCanceledException)
        {
            question.Status = QuestionStatus.Failed;
            question.ProcessingError =
                "A análise foi interrompida. Tente analisar novamente.";
            question.NormalizationProcessingMilliseconds =
                stopwatch.ElapsedMilliseconds;
            question.UpdatedAt = DateTimeOffset.UtcNow;
            db.Entry(question).State = EntityState.Modified;
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogWarning(
                "A análise da ideia manual {QuestionId} foi interrompida.",
                question.Id);
            return Result(
                question,
                message: question.ProcessingError);
        }
        catch (Exception exception)
        {
            question.Status = QuestionStatus.Failed;
            question.ProcessingError = UserMessage(exception);
            question.NormalizationProcessingMilliseconds =
                stopwatch.ElapsedMilliseconds;
            question.UpdatedAt = DateTimeOffset.UtcNow;
            db.Entry(question).State = EntityState.Modified;
            await db.SaveChangesAsync(CancellationToken.None);
            logger.LogError(
                exception,
                "Falha ao analisar a ideia manual {QuestionId}.",
                question.Id);
            return Result(
                question,
                message: question.ProcessingError);
        }
    }

    private async Task<IReadOnlyList<SimilarityMatch>> FindMatchesAsync(
        Guid questionId,
        EmbeddingGenerationResult embedding,
        CancellationToken cancellationToken)
    {
        var candidates = await db.Embeddings
            .AsNoTracking()
            .Where(item =>
                item.QuestionId != questionId &&
                item.Provider == embedding.Provider &&
                item.Model == embedding.Model &&
                item.Dimensions == embedding.Values.Memory.Length)
            .ToListAsync(cancellationToken);
        return candidates
            .Select(item => new SimilarityMatch(
                item.QuestionId,
                CosineSimilarity(item.Values, embedding.Values)))
            .Where(item =>
                item.Similarity >= _options.DuplicateSimilarityThreshold)
            .OrderByDescending(item => item.Similarity)
            .Take(5)
            .ToArray();
    }

    private async Task<bool> ReplaceEmbeddingAsync(
        Question question,
        EmbeddingGenerationResult result,
        CancellationToken cancellationToken)
    {
        var current = await db.Embeddings
            .SingleOrDefaultAsync(
                item => item.QuestionId == question.Id,
                cancellationToken);
        if (current is not null)
        {
            current.Provider = result.Provider;
            current.Model = result.Model;
            current.Dimensions = result.Values.Memory.Length;
            current.Values = result.Values;
            current.InputTokens = result.InputTokens;
            current.EstimatedCost = result.EstimatedCost;
            current.UpdatedAt = DateTimeOffset.UtcNow;
            question.Embedding = current;
            return false;
        }

        question.Embedding = new Embedding
        {
            QuestionId = question.Id,
            Question = question,
            Provider = result.Provider,
            Model = result.Model,
            Dimensions = result.Values.Memory.Length,
            Values = result.Values,
            InputTokens = result.InputTokens,
            EstimatedCost = result.EstimatedCost
        };
        return true;
    }

    private void EnsureIndependentCluster(Question question)
    {
        var cluster = question.Cluster;
        if (cluster is null)
        {
            cluster = new QuestionCluster();
            question.Cluster = cluster;
            db.Entry(cluster).State = EntityState.Added;
        }

        cluster.ConsolidatedQuestion = question.Text;
        cluster.PeopleCount = 1;
        cluster.NoveltyScore = question.HasDifferentApproach ? 0.8 : 1;
        cluster.RelevanceScore = 0.9;
        cluster.GeneralInterestScore = 0.85;
        cluster.Score =
            70 + PriorityWeight(question.Priority);
    }

    private void ApplyBrief(
        Question question,
        ContentIdeaNormalizationResult result)
    {
        var brief = result.Brief;
        question.Text = brief.NormalizedQuestion.Trim();
        question.NormalizedText = Normalize(question.Text);
        question.ProvisionalTitle = brief.ProvisionalTitle.Trim();
        question.Subject = brief.Subject.Trim();
        question.Category = brief.Category.Trim();
        question.Approach = brief.Approach.Trim();
        question.Hook = brief.Hook.Trim();
        question.MainPointsJson =
            JsonSerializer.Serialize(brief.MainPoints, JsonOptions);
        question.KeywordsJson =
            JsonSerializer.Serialize(brief.Keywords, JsonOptions);
        question.SearchTermsJson =
            JsonSerializer.Serialize(brief.SearchTerms, JsonOptions);
        question.SuggestedDurationSeconds =
            SceneDurationPlanner.ClampDesiredDuration(
            brief.SuggestedDurationSeconds,
            _shortsOptions.TargetSceneCount,
            _shortsOptions.MinSceneDurationSeconds,
            _shortsOptions.MaxSceneDurationSeconds);
        question.Complexity = brief.Complexity.Trim();
        question.NormalizationProvider = result.Provider;
        question.NormalizationModel = result.Model;
        question.NormalizationInputTokens = result.InputTokens;
        question.NormalizationOutputTokens = result.OutputTokens;
    }

    private static string BuildEmbeddingText(Question question) =>
        string.Equals(
            question.RawInput,
            question.Text,
            StringComparison.OrdinalIgnoreCase)
            ? question.Text
            : $"{question.RawInput}\n{question.Text}";

    private async Task<decimal> CalculateNormalizationCostAsync(
        ContentIdeaNormalizationResult result,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var price = await db.ApiPrices
            .AsNoTracking()
            .Where(item =>
                item.Provider == result.Provider &&
                (item.Model == result.Model ||
                 (result.Model.StartsWith("gpt-5-nano-") &&
                  item.Model == "gpt-5-nano")) &&
                item.EffectiveFrom <= now &&
                (item.EffectiveTo == null || item.EffectiveTo > now) &&
                item.InputTokenPricePerMillion != null &&
                item.OutputTokenPricePerMillion != null)
            .OrderByDescending(item => item.EffectiveFrom)
            .Select(item => new
            {
                item.InputTokenPricePerMillion,
                item.OutputTokenPricePerMillion
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (price is null)
        {
            return 0;
        }

        return result.InputTokens *
               price.InputTokenPricePerMillion!.Value / 1_000_000m +
               result.OutputTokens *
               price.OutputTokenPricePerMillion!.Value / 1_000_000m;
    }

    private async Task<Question> FindManualAsync(
        Guid questionId,
        CancellationToken cancellationToken) =>
        await db.Questions
            .Include(item => item.Cluster)
                .ThenInclude(item => item!.GeneratedVideos)
            .SingleOrDefaultAsync(
                item =>
                    item.Id == questionId &&
                    (item.Source == ContentSource.Manual ||
                     item.Source == ContentSource.EditorialQueue),
                cancellationToken)
        ?? throw new KeyNotFoundException("Ideia cadastrada não encontrada.");

    private async Task<string?> FindDirectDuplicateAsync(
        string rawInput,
        CancellationToken cancellationToken)
    {
        var normalized = Normalize(rawInput);
        var existingQuestions = await db.Questions
            .AsNoTracking()
            .Where(item =>
                item.Status != QuestionStatus.Rejected &&
                item.Status != QuestionStatus.Failed)
            .Select(item => new
            {
                item.Text,
                item.RawInput,
                item.NormalizedText
            })
            .ToListAsync(cancellationToken);
        var existingQuestion = existingQuestions
            .Select(item => new
            {
                Text = string.IsNullOrWhiteSpace(item.Text)
                    ? item.RawInput
                    : item.Text,
                Similarity = TokenSetSimilarity(
                    normalized,
                    string.IsNullOrWhiteSpace(item.NormalizedText)
                        ? Normalize(item.RawInput)
                        : item.NormalizedText)
            })
            .Where(item =>
                item.Similarity >= _options.DuplicateSimilarityThreshold)
            .OrderByDescending(item => item.Similarity)
            .FirstOrDefault();
        if (existingQuestion is not null)
        {
            return existingQuestion.Similarity >= 0.999
                ? "Pergunta não adicionada porque já existe: " +
                  $"“{existingQuestion.Text}”."
                : "Pergunta não adicionada porque é semelhante a: " +
                  $"“{existingQuestion.Text}”.";
        }

        var projects = await db.Projects
            .AsNoTracking()
            .Where(item => item.OriginalQuestion != "")
            .Select(item => new
            {
                item.OriginalQuestion,
                item.Title
            })
            .ToListAsync(cancellationToken);
        var similarProject = projects
            .Select(item => new
            {
                item.OriginalQuestion,
                item.Title,
                Similarity = TokenSetSimilarity(
                    normalized,
                    Normalize(item.OriginalQuestion))
            })
            .Where(item =>
                item.Similarity >= _options.DuplicateSimilarityThreshold)
            .OrderByDescending(item => item.Similarity)
            .FirstOrDefault();
        return similarProject is null
            ? null
            : "Pergunta não adicionada porque é semelhante ao projeto " +
              $"“{similarProject.Title}”: “{similarProject.OriginalQuestion}”.";
    }

    private async Task RemoveRejectedDuplicateAsync(
        Question question,
        CancellationToken cancellationToken)
    {
        var clusterId = question.ClusterId;
        db.Questions.Remove(question);
        await db.SaveChangesAsync(cancellationToken);
        if (!clusterId.HasValue)
        {
            return;
        }

        var orphan = await db.QuestionClusters
            .Include(item => item.Questions)
            .Include(item => item.GeneratedVideos)
            .SingleOrDefaultAsync(
                item => item.Id == clusterId.Value,
                cancellationToken);
        if (orphan is not null &&
            orphan.Questions.Count == 0 &&
            orphan.GeneratedVideos.Count == 0)
        {
            db.QuestionClusters.Remove(orphan);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task<Question> FindEditableAsync(
        Guid questionId,
        CancellationToken cancellationToken)
    {
        var question = await FindManualAsync(questionId, cancellationToken);
        if (question.Cluster?.GeneratedVideos.Count > 0 ||
            question.Status is QuestionStatus.Selected or
                QuestionStatus.Answered)
        {
            throw new InvalidOperationException(
                "A ideia já entrou no pipeline e não pode mais ser editada.");
        }

        return question;
    }

    private static ManualContentIdeaResult Result(
        Question question,
        bool enqueued = false,
        string? message = null) =>
        new(
            question.Id,
            question.Status,
            question.Status == QuestionStatus.NeedsReview,
            enqueued || question.Status == QuestionStatus.Selected,
            message);

    private static string ValidateIdea(string idea)
    {
        var value = idea?.Trim() ?? "";
        if (value.Length == 0)
        {
            throw new ArgumentException("Informe uma ideia.");
        }

        if (value.Length > 2_000)
        {
            throw new ArgumentException(
                "A ideia deve ter no máximo 2.000 caracteres.");
        }

        return value;
    }

    private static int PriorityWeight(ContentPriority priority) =>
        priority switch
        {
            ContentPriority.Mandatory => 2_000,
            ContentPriority.High => 1_000,
            _ => 0
        };

    private static double CosineSimilarity(Vector left, Vector right)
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

    private static double TokenSetSimilarity(string left, string right)
    {
        var leftTokens = left
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        var rightTokens = right
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .ToHashSet(StringComparer.Ordinal);
        if (leftTokens.Count == 0 || rightTokens.Count == 0)
        {
            return 0;
        }

        var intersection = leftTokens.Count(rightTokens.Contains);
        return 2d * intersection /
               (leftTokens.Count + rightTokens.Count);
    }

    private static void ValidateRequest(
        CreateManualContentIdeaRequest request)
    {
        if (request.Source is not ContentSource.Manual and
            not ContentSource.EditorialQueue)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                "A entrada cadastrada deve ser manual ou da fila editorial.");
        }

        if (!Enum.IsDefined(request.Kind))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                "O formato de vídeo informado é inválido.");
        }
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

        return WhitespaceRegex().Replace(builder.ToString(), " ").Trim();
    }

    private static string UserMessage(Exception exception) =>
        exception is ProviderException provider
            ? provider.UserMessage
            : exception.Message.Length <= 1_000
                ? exception.Message
                : exception.Message[..1_000];

    private sealed record SimilarityMatch(Guid QuestionId, double Similarity);

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

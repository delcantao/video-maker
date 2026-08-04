using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class ShortsAutomationTests
{
    [Fact]
    public void PgvectorNearestQuestionQueryTranslatesForPostgres()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseNpgsql(
                "Host=localhost;Database=translation-only",
                npgsql => npgsql.UseVector())
            .Options;
        using var db = new VideoMakerDbContext(options);
        var vector = new Vector(new[] { 1f, 0f, 0f });

        var sql = db.Embeddings
            .AsNoTracking()
            .Where(item =>
                item.Dimensions == 3 &&
                item.Provider == "Fake" &&
                item.Model == "fake-embedding")
            .OrderBy(item => item.Values.CosineDistance(vector))
            .Select(item => new
            {
                item.QuestionId,
                Distance = item.Values.CosineDistance(vector)
            })
            .Take(1)
            .ToQueryString();

        Assert.Contains("ORDER BY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<=>", sql, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedShortReturnsToAutomationAfterProjectRetry()
    {
        await using var db = CreateDb();
        var cluster = new QuestionCluster
        {
            ConsolidatedQuestion = "Como funcionam os cabos submarinos?",
            Status = QuestionClusterStatus.Failed
        };
        var project = new VideoProject
        {
            Kind = ProjectKind.YouTubeShort,
            OriginalQuestion = cluster.ConsolidatedQuestion,
            Title = "Cabos submarinos",
            Status = ProjectStatus.Generating
        };
        var activeProjectJob = new ProjectJob
        {
            Project = project,
            ProjectId = project.Id,
            Type = JobType.GenerateDraft,
            Status = JobStatus.Running
        };
        project.Jobs.Add(activeProjectJob);
        var video = new GeneratedVideo
        {
            QuestionCluster = cluster,
            Project = project,
            Status = GeneratedVideoStatus.Failed,
            Error = "Duração inválida.",
            CompletedAt = DateTimeOffset.UtcNow
        };
        db.GeneratedVideos.Add(video);
        await db.SaveChangesAsync();
        var service = new ShortsAutomationService(
            db,
            new StubCommentProvider([]),
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions()),
            NullLogger<ShortsAutomationService>.Instance);

        Assert.Equal(0, await service.AdvanceJobsAsync(default));
        Assert.Equal(GeneratedVideoStatus.Failed, video.Status);

        activeProjectJob.Status = JobStatus.Completed;
        activeProjectJob.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        Assert.Equal(1, await service.AdvanceJobsAsync(default));

        Assert.Equal(GeneratedVideoStatus.Generating, video.Status);
        Assert.Null(video.Error);
        Assert.Null(video.CompletedAt);
        Assert.Equal(
            QuestionClusterStatus.Processing,
            cluster.Status);
    }

    [Fact]
    public async Task ReadyShortQueuesRenderAsNewProjectJob()
    {
        await using var db = CreateDb();
        var cluster = new QuestionCluster
        {
            ConsolidatedQuestion = "Como funcionam os cabos submarinos?",
            Status = QuestionClusterStatus.Processing
        };
        var project = new VideoProject
        {
            Kind = ProjectKind.YouTubeShort,
            OriginalQuestion = cluster.ConsolidatedQuestion,
            Title = "Cabos submarinos",
            Status = ProjectStatus.WaitingApproval
        };
        var scene = new Scene
        {
            Project = project,
            ProjectId = project.Id,
            Order = 1,
            Narration = "A internet cruza oceanos por cabos de fibra óptica.",
            Status = SceneStatus.Approved
        };
        scene.Assets.AddRange(
        [
            new Asset
            {
                Scene = scene,
                SceneId = scene.Id,
                Type = AssetType.Audio,
                FilePath = "audio.mp3"
            },
            new Asset
            {
                Scene = scene,
                SceneId = scene.Id,
                Type = AssetType.Subtitle,
                FilePath = "subtitle.srt"
            },
            new Asset
            {
                Scene = scene,
                SceneId = scene.Id,
                Type = AssetType.Image,
                FilePath = "visual.jpg"
            }
        ]);
        project.Scenes.Add(scene);
        var video = new GeneratedVideo
        {
            QuestionCluster = cluster,
            Project = project,
            Status = GeneratedVideoStatus.Generating
        };
        db.GeneratedVideos.Add(video);
        await db.SaveChangesAsync();
        var service = new ShortsAutomationService(
            db,
            new StubCommentProvider([]),
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions()),
            NullLogger<ShortsAutomationService>.Instance);

        Assert.Equal(1, await service.AdvanceJobsAsync(default));

        var renderJob = await db.Jobs.SingleAsync(item =>
            item.ProjectId == project.Id &&
            item.Type == JobType.Render);
        Assert.Equal(JobStatus.Pending, renderJob.Status);
        Assert.Equal(ProjectStatus.Rendering, project.Status);
        Assert.Equal(GeneratedVideoStatus.Rendering, video.Status);
    }

    [Fact]
    public async Task AutomaticCycleSkipsCommentImportWithoutCommentsPermission()
    {
        await using var db = CreateDb();
        var provider = new CountingCommentProvider();
        var service = new ShortsAutomationService(
            db,
            provider,
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            new ScopeOnlyYouTubeService(),
            null!,
            Options.Create(new ShortsOptions()),
            NullLogger<ShortsAutomationService>.Instance);

        var result = await service.RunCycleAsync(default);

        Assert.Equal(0, result.Imported);
        Assert.Equal(0, provider.CallCount);
    }

    [Fact]
    public async Task CommentProcessingErrorIsLimitedToDatabaseColumn()
    {
        await using var db = CreateDb();
        var comment = new Comment
        {
            Provider = "YouTube",
            ExternalCommentId = "comment-with-error",
            VideoExternalId = "video-1",
            AuthorName = "Ana",
            Text = "#inaeresponde Como esta pergunta deveria ser processada?",
            PublishedAt = DateTimeOffset.UtcNow,
            Url = "https://youtube.test/comment-with-error"
        };
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        var service = new ShortsAutomationService(
            db,
            new StubCommentProvider([]),
            new ThrowingEmbeddingProvider(new string('x', 900)),
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions()),
            NullLogger<ShortsAutomationService>.Instance);

        Assert.Equal(0, await service.ProcessCommentsAsync(default));

        Assert.Equal(CommentProcessingStatus.Error, comment.Status);
        Assert.NotNull(comment.RejectionReason);
        Assert.Equal(500, comment.RejectionReason.Length);
    }

    [Fact]
    public async Task CommentWithoutRequiredHashtagIsRejectedBeforeEmbedding()
    {
        await using var db = CreateDb();
        var comment = CreateImportedComment(
            "missing-hashtag",
            "Por que o céu é azul?");
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        var embedding = new CapturingEmbeddingProvider();
        var service = CreateCommentProcessingService(db, embedding);

        Assert.Equal(1, await service.ProcessCommentsAsync(default));

        Assert.Equal(CommentProcessingStatus.Rejected, comment.Status);
        Assert.NotNull(comment.RejectionReason);
        Assert.Contains(
            "#InaêResponde",
            comment.RejectionReason,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, embedding.CallCount);
        Assert.Empty(db.Questions);
    }

    [Fact]
    public async Task TaggedContextDependentQuestionIsRejectedBeforeEmbedding()
    {
        await using var db = CreateDb();
        var comment = CreateImportedComment(
            "vague-question",
            "Será que é IA? #inaeresponde");
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        var embedding = new CapturingEmbeddingProvider();
        var service = CreateCommentProcessingService(db, embedding);

        Assert.Equal(1, await service.ProcessCommentsAsync(default));

        Assert.Equal(CommentProcessingStatus.Rejected, comment.Status);
        Assert.NotNull(comment.RejectionReason);
        Assert.Contains(
            "Pergunta vaga",
            comment.RejectionReason,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0, embedding.CallCount);
        Assert.Empty(db.Questions);
    }

    [Fact]
    public async Task RequiredHashtagIsRemovedFromQuestionAndEmbedding()
    {
        await using var db = CreateDb();
        var comment = CreateImportedComment(
            "valid-tagged-question",
            "#InaêResponde Será que leões vencem tigres?");
        db.Comments.Add(comment);
        await db.SaveChangesAsync();
        var embedding = new CapturingEmbeddingProvider();
        var service = CreateCommentProcessingService(db, embedding);

        Assert.Equal(1, await service.ProcessCommentsAsync(default));

        Assert.Equal(CommentProcessingStatus.Processed, comment.Status);
        Assert.Equal(1, embedding.CallCount);
        Assert.Equal(
            "Será que leões vencem tigres?",
            embedding.LastText);
        var question = await db.Questions.SingleAsync();
        Assert.Equal("Será que leões vencem tigres?", question.RawInput);
        Assert.Equal("Será que leões vencem tigres?", question.Text);
        Assert.DoesNotContain(
            "#inaeresponde",
            question.Cluster!.ConsolidatedQuestion,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ImportsFiltersGroupsAndQueuesOnlyOneVideo()
    {
        await using var db = CreateDb();
        var provider = new StubCommentProvider(
        [
            new(
                "YouTube",
                "comment-1",
                "video-1",
                "Ana",
                "Por que Marte tem a cor vermelha? #inaeresponde",
                DateTimeOffset.UtcNow.AddMinutes(-3),
                12,
                2,
                "https://youtube.test/1"),
            new(
                "YouTube",
                "comment-2",
                "video-1",
                "Bia",
                "#inaeresponde Como é que Marte ficou vermelho?",
                DateTimeOffset.UtcNow.AddMinutes(-2),
                4,
                1,
                "https://youtube.test/2"),
            new(
                "YouTube",
                "comment-3",
                "video-1",
                "Caio",
                "#inaeresponde 🔥🔥🔥🔥",
                DateTimeOffset.UtcNow.AddMinutes(-1),
                99,
                0,
                "https://youtube.test/3")
        ]);
        var options = Options.Create(new ShortsOptions
        {
            MaxVideosPerDay = 1,
            SimilarityThreshold = 0.90,
            MinimumCommentLength = 8,
            Embedding = new EmbeddingOptions
            {
                Provider = "Fake",
                Dimensions = 3
            }
        });
        var service = new ShortsAutomationService(
            db,
            provider,
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            null!,
            null!,
            options,
            NullLogger<ShortsAutomationService>.Instance);

        Assert.Equal(3, await service.ImportCommentsAsync(default));
        Assert.Equal(0, await service.ImportCommentsAsync(default));
        Assert.Equal(3, await service.ProcessCommentsAsync(default));
        Assert.Equal(2, await db.Questions.CountAsync());
        Assert.Equal(1, await db.QuestionClusters.CountAsync());
        var cluster = await db.QuestionClusters.SingleAsync();
        Assert.Equal(2, cluster.PeopleCount);
        Assert.Equal(16, cluster.TotalLikes);
        Assert.True(cluster.Score > 0);
        Assert.DoesNotContain(
            "#inaeresponde",
            cluster.ConsolidatedQuestion,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            1,
            await db.Comments.CountAsync(item =>
                item.Status == CommentProcessingStatus.Rejected));

        Assert.Equal(1, await service.QueueTopQuestionsAsync(default));
        var video = await db.GeneratedVideos
            .Include(item => item.Jobs)
            .SingleAsync();
        Assert.Equal(GeneratedVideoStatus.Queued, video.Status);
        Assert.Single(video.Jobs);
        Assert.Equal(JobStatus.Pending, video.Jobs[0].Status);

        Assert.Equal(1, await service.AdvanceJobsAsync(default));
        var project = await db.Projects
            .Include(item => item.Jobs)
            .SingleAsync();
        Assert.Equal(ProjectKind.YouTubeShort, project.Kind);
        Assert.Equal("9:16", project.AspectRatio);
        Assert.Equal(1080, project.OutputWidth);
        Assert.Equal(1920, project.OutputHeight);
        Assert.False(project.BurnSubtitles);
        Assert.Equal(DefaultCharacters.InaeId, project.CharacterId);
        Assert.Contains("#InaêResponde", project.GenerationNotes);
        Assert.Contains(
            project.Jobs,
            item => item.Type == JobType.GenerateDraft);
    }

    [Fact]
    public async Task MandatoryManualIdeaWinsDailySlotAndReusesProjectPipeline()
    {
        await using var db = CreateDb();
        var normalCluster = new QuestionCluster
        {
            ConsolidatedQuestion = "Pergunta normal",
            Status = QuestionClusterStatus.Ready,
            Score = 999
        };
        normalCluster.Questions.Add(new Question
        {
            Cluster = normalCluster,
            Source = ContentSource.Manual,
            RawInput = "Pergunta normal",
            Text = "Pergunta normal",
            NormalizedText = "pergunta normal",
            Status = QuestionStatus.Approved,
            Priority = ContentPriority.Normal
        });
        var characterId = Guid.NewGuid();
        var mandatoryCluster = new QuestionCluster
        {
            ConsolidatedQuestion = "Como os cabos atravessam o oceano?",
            Status = QuestionClusterStatus.Ready,
            Score = 1
        };
        mandatoryCluster.Questions.Add(new Question
        {
            Cluster = mandatoryCluster,
            Source = ContentSource.Manual,
            RawInput = "Cabos submarinos",
            Text = "Como os cabos atravessam o oceano?",
            NormalizedText = "como os cabos atravessam o oceano",
            ProvisionalTitle = "A internet passa pelo fundo do mar?",
            Approach = "Explicar fibra óptica e estações de chegada.",
            Hook = "A mensagem atravessa o fundo do mar.",
            MainPointsJson = "[\"fibra óptica\",\"estações\"]",
            SuggestedDurationSeconds = 60,
            Status = QuestionStatus.Approved,
            Priority = ContentPriority.Mandatory,
            CharacterId = characterId,
            NormalizationProvider = "OpenAI",
            NormalizationModel = "gpt-5-nano",
            NormalizationInputTokens = 100,
            NormalizationOutputTokens = 50,
            NormalizationEstimatedCost = .000025m
        });
        db.QuestionClusters.AddRange(normalCluster, mandatoryCluster);
        await db.SaveChangesAsync();
        var service = new ShortsAutomationService(
            db,
            new StubCommentProvider([]),
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions
            {
                MaxVideosPerDay = 1,
                DesiredDurationSeconds = 45
            }),
            NullLogger<ShortsAutomationService>.Instance);

        Assert.Equal(1, await service.QueueTopQuestionsAsync(default));
        var queued = await db.GeneratedVideos
            .Include(item => item.QuestionCluster)
            .SingleAsync();
        Assert.Equal(mandatoryCluster.Id, queued.QuestionClusterId);

        Assert.Equal(1, await service.AdvanceJobsAsync(default));
        var project = await db.Projects
            .Include(item => item.ApiUsages)
            .SingleAsync();
        Assert.Equal(characterId, project.CharacterId);
        Assert.Equal(54, project.DesiredDurationSeconds);
        Assert.Equal(
            "A internet passa pelo fundo do mar?",
            project.Title);
        Assert.Contains(
            "Não mencione comentários",
            project.GenerationNotes);
        var normalization = Assert.Single(project.ApiUsages);
        Assert.Equal(
            ApiOperations.NormalizeContentIdea,
            normalization.Operation);
        Assert.Equal(.000025m, normalization.EstimatedCost);
    }

    [Theory]
    [InlineData(
        ProjectKind.YouTubeShort,
        "9:16",
        45,
        6,
        "short-text-model")]
    [InlineData(
        ProjectKind.Standard,
        "16:9",
        60,
        12,
        null)]
    [InlineData(
        ProjectKind.LongForm,
        "16:9",
        null,
        null,
        "gpt-5.6-sol")]
    public async Task EditorialQueueCreatesRequestedProjectProfile(
        ProjectKind kind,
        string expectedAspectRatio,
        int? expectedDuration,
        int? expectedSceneCount,
        string? expectedTextModel)
    {
        await using var db = CreateDb();
        var cluster = new QuestionCluster
        {
            ConsolidatedQuestion = "Como funcionam os cabos submarinos?",
            Status = QuestionClusterStatus.Ready,
            Score = 80
        };
        cluster.Questions.Add(new Question
        {
            Cluster = cluster,
            Source = ContentSource.EditorialQueue,
            TargetKind = kind,
            RawInput = cluster.ConsolidatedQuestion,
            Text = cluster.ConsolidatedQuestion,
            NormalizedText = "como funcionam os cabos submarinos",
            Status = QuestionStatus.Approved,
            SuggestedDurationSeconds = 45
        });
        db.QuestionClusters.Add(cluster);
        await db.SaveChangesAsync();
        var service = new ShortsAutomationService(
            db,
            new StubCommentProvider([]),
            new StubEmbeddingProvider(),
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions
            {
                TextModel = "short-text-model",
                TargetSceneCount = 6,
                DesiredDurationSeconds = 45,
                MinSceneDurationSeconds = 5,
                MaxSceneDurationSeconds = 9
            }),
            NullLogger<ShortsAutomationService>.Instance,
            Options.Create(new EditorialQueueOptions
            {
                Enabled = true,
                MaxPublicationsPerDay = 1
            }),
            Options.Create(new SceneGenerationOptions
            {
                DesiredProjectDurationSeconds = 60,
                TargetSceneCount = 12,
                MinSceneDurationSeconds = 3,
                MaxSceneDurationSeconds = 6
            }),
            Options.Create(new LongFormGenerationOptions
            {
                TextModel = "gpt-5.6-sol",
                MinSceneDurationSeconds = 8,
                MaxSceneDurationSeconds = 12
            }),
            Options.Create(new FfmpegOptions
            {
                Width = 1280,
                Height = 720
            }));

        Assert.Equal(
            1,
            await service.QueueEditorialQuestionsAsync(default));
        var video = await db.GeneratedVideos.SingleAsync();
        Assert.Equal(ContentSource.EditorialQueue, video.Source);
        Assert.Equal(kind, video.Kind);

        Assert.Equal(1, await service.AdvanceJobsAsync(default));
        var project = await db.Projects.SingleAsync();
        Assert.Equal(kind, project.Kind);
        Assert.Equal(expectedAspectRatio, project.AspectRatio);
        Assert.Equal(expectedDuration, project.DesiredDurationSeconds);
        Assert.Equal(expectedSceneCount, project.TargetSceneCount);
        Assert.Equal(expectedTextModel, project.TextModel);
    }

    private static VideoMakerDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new VideoMakerDbContext(options);
    }

    private static Comment CreateImportedComment(
        string externalCommentId,
        string text) =>
        new()
        {
            Provider = "YouTube",
            ExternalCommentId = externalCommentId,
            VideoExternalId = "video-1",
            AuthorName = "Ana",
            Text = text,
            PublishedAt = DateTimeOffset.UtcNow,
            Url = $"https://youtube.test/{externalCommentId}"
        };

    private static ShortsAutomationService CreateCommentProcessingService(
        VideoMakerDbContext db,
        IEmbeddingProvider embedding) =>
        new(
            db,
            new StubCommentProvider([]),
            embedding,
            new StubCharacterService(),
            null!,
            null!,
            Options.Create(new ShortsOptions()),
            NullLogger<ShortsAutomationService>.Instance);

    private sealed class StubCommentProvider(
        IReadOnlyList<ImportedComment> comments) : ICommentProvider
    {
        public string ProviderName => "YouTube";
        public bool IsConfigured => true;

        public Task<IReadOnlyList<ImportedComment>>
            FetchOwnChannelCommentsAsync(
                DateTimeOffset? publishedAfter,
                CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<ImportedComment>>(
                comments
                    .Where(item =>
                        !publishedAfter.HasValue ||
                        item.PublishedAt > publishedAfter)
                    .ToArray());
        }
    }

    private sealed class CountingCommentProvider : ICommentProvider
    {
        public string ProviderName => "YouTube";
        public bool IsConfigured => true;
        public int CallCount { get; private set; }

        public Task<IReadOnlyList<ImportedComment>>
            FetchOwnChannelCommentsAsync(
                DateTimeOffset? publishedAfter,
                CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult<IReadOnlyList<ImportedComment>>([]);
        }
    }

    private sealed class ScopeOnlyYouTubeService : IYouTubeService
    {
        public bool IsConfigured => true;

        public string CreateAuthorizationUrl(string state) =>
            throw new NotSupportedException();

        public Task CompleteAuthorizationAsync(
            string authorizationCode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsConnectedAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> HasUploadPermissionAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(true);

        public Task<bool> HasCommentsPermissionAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<YouTubeConnectedAccount?> GetConnectedAccountAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<YouTubeConnectedAccount?>(null);

        public Task<YouTubePublishResult> PublishAsync(
            YouTubePublishRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubEmbeddingProvider : IEmbeddingProvider
    {
        public string ProviderName => "Fake";

        public Task<EmbeddingGenerationResult> GenerateAsync(
            string text,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new EmbeddingGenerationResult(
                ProviderName,
                "fake-embedding",
                new Vector(new[] { 1f, 0f, 0f }),
                8,
                0));
        }
    }

    private sealed class CapturingEmbeddingProvider : IEmbeddingProvider
    {
        public string ProviderName => "Fake";
        public int CallCount { get; private set; }
        public string? LastText { get; private set; }

        public Task<EmbeddingGenerationResult> GenerateAsync(
            string text,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CallCount++;
            LastText = text;
            return Task.FromResult(new EmbeddingGenerationResult(
                ProviderName,
                "fake-embedding",
                new Vector(new[] { 1f, 0f, 0f }),
                8,
                0));
        }
    }

    private sealed class ThrowingEmbeddingProvider(string message)
        : IEmbeddingProvider
    {
        public string ProviderName => "Fake";

        public Task<EmbeddingGenerationResult> GenerateAsync(
            string text,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException(message);
    }

    private sealed class StubCharacterService : ICharacterService
    {
        public Task<Character> ResolveAsync(
            Guid? characterId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new Character
            {
                Id = characterId ?? DefaultCharacters.InaeId,
                Name = "Inaê",
                SystemPrompt = "Identidade da Inaê",
                VoiceProvider = "Fake",
                IsDefault = true
            });
        }

        public Task<ProjectCharacterSnapshot> EnsureProjectCharacterAsync(
            VideoProject project,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<Character> SaveAsync(
            Guid? characterId,
            CharacterSettings settings,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(
            Guid characterId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

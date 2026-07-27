using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pgvector;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class ShortsAutomationTests
{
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
                "Por que Marte tem a cor vermelha?",
                DateTimeOffset.UtcNow.AddMinutes(-3),
                12,
                2,
                "https://youtube.test/1"),
            new(
                "YouTube",
                "comment-2",
                "video-1",
                "Bia",
                "Como é que Marte ficou vermelho?",
                DateTimeOffset.UtcNow.AddMinutes(-2),
                4,
                1,
                "https://youtube.test/2"),
            new(
                "YouTube",
                "comment-3",
                "video-1",
                "Caio",
                "🔥🔥🔥🔥",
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
        Assert.Equal(DefaultCharacters.InaeId, project.CharacterId);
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
            SuggestedDurationSeconds = 52,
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
        Assert.Equal(52, project.DesiredDurationSeconds);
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

    private static VideoMakerDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new VideoMakerDbContext(options);
    }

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

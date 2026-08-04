using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pgvector;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Shorts;

namespace VideoMaker.Tests;

public sealed class ManualContentIdeaTests
{
    [Theory]
    [InlineData(
        "Por que Saturno tem anéis?",
        "Por que Saturno tem anéis?")]
    [InlineData(
        "Buracos negros",
        "O que aconteceria se alguém caísse em um buraco negro?")]
    public async Task CreatesStructuredIdeaFromQuestionOrVagueTopic(
        string input,
        string normalizedQuestion)
    {
        await using var db = CreateDb();
        var normalizer = new StubNormalizer(raw =>
            Brief(normalizedQuestion, raw));
        var service = CreateService(db, normalizer: normalizer);

        var result = await service.CreateAsync(
            Request(input),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.Equal(QuestionStatus.Approved, result.Status);
        Assert.Equal(ContentSource.Manual, question.Source);
        Assert.Equal(input, question.RawInput);
        Assert.Equal(normalizedQuestion, question.Text);
        Assert.Equal("Ciência", question.Category);
        Assert.NotNull(question.MainPointsJson);
        Assert.NotNull(question.Embedding);
        Assert.Single(db.QuestionClusters);
    }

    [Fact]
    public async Task ClampsSuggestedDurationToShortSceneCapacity()
    {
        await using var db = CreateDb();
        var normalizer = new StubNormalizer(raw =>
            Brief(
                "Como a internet atravessa o oceano?",
                raw,
                suggestedDurationSeconds: 60));
        var service = CreateService(db, normalizer: normalizer);

        await service.CreateAsync(
            Request("Cabos submarinos"),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.Equal(54, question.SuggestedDurationSeconds);
    }

    [Fact]
    public async Task AppliesDefaultOrSelectedCharacter()
    {
        await using var db = CreateDb();
        var selectedId = Guid.NewGuid();
        var characters = new StubCharacterService();
        var service = CreateService(db, characters: characters);

        var first = await service.CreateAsync(
            Request("Ideia padrão"),
            default);
        var second = await service.CreateAsync(
            Request("Ideia selecionada", characterId: selectedId),
            default);

        Assert.Equal(
            DefaultCharacters.InaeId,
            (await db.Questions.FindAsync(first.QuestionId))!.CharacterId);
        Assert.Equal(
            selectedId,
            (await db.Questions.FindAsync(second.QuestionId))!.CharacterId);
    }

    [Fact]
    public async Task DetectsDuplicateFromYouTubeComment()
    {
        await using var db = CreateDb();
        await AddExistingQuestionAsync(
            db,
            ContentSource.YouTubeComment,
            QuestionStatus.Unique);
        var service = CreateService(db);

        var result = await service.CreateAsync(
            Request("Se a Terra gira, por que não percebemos?"),
            default);
        var duplicates = await service.GetDuplicatesAsync(
            result.QuestionId,
            default);

        Assert.Equal(QuestionStatus.NeedsReview, result.Status);
        Assert.True(result.HasDuplicates);
        Assert.Single(duplicates);
        Assert.Equal(ContentSource.YouTubeComment, duplicates[0].Source);
        Assert.Equal(1d, duplicates[0].Similarity, 6);
    }

    [Fact]
    public async Task DetectsDuplicateFromPublishedVideo()
    {
        await using var db = CreateDb();
        var existing = await AddExistingQuestionAsync(
            db,
            ContentSource.Manual,
            QuestionStatus.Answered,
            publishedUrl: "https://youtube.test/watch/earth");
        var service = CreateService(db);

        var result = await service.CreateAsync(
            Request("Por que não sentimos o giro da Terra?"),
            default);
        var duplicate = Assert.Single(
            await service.GetDuplicatesAsync(result.QuestionId, default));

        Assert.Equal(existing.Id, duplicate.QuestionId);
        Assert.Equal(
            "https://youtube.test/watch/earth",
            duplicate.PublishedVideoUrl);
    }

    [Fact]
    public async Task PreservesPriorityAndQueuesGenerateNow()
    {
        await using var db = CreateDb();
        var shorts = new StubShortsAutomation();
        var service = CreateService(db, shorts: shorts);

        var result = await service.CreateAsync(
            Request(
                "Como o GPS sabe onde estamos?",
                priority: ContentPriority.Mandatory,
                generateNow: true),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.Equal(ContentPriority.Mandatory, question.Priority);
        Assert.True(question.GenerateImmediately);
        Assert.True(result.Enqueued);
        Assert.Equal(question.Id, shorts.LastQueuedQuestionId);
        Assert.Equal(1, shorts.AdvanceCalls);
    }

    [Fact]
    public async Task AddsApprovedIdeaToQueueWithoutAdvancing()
    {
        await using var db = CreateDb();
        var shorts = new StubShortsAutomation();
        var service = CreateService(db, shorts: shorts);
        var created = await service.CreateAsync(
            Request("Como funcionam cabos submarinos?"),
            default);

        var queued = await service.QueueAsync(
            created.QuestionId,
            startImmediately: false,
            default);

        Assert.True(queued.Enqueued);
        Assert.Equal(created.QuestionId, shorts.LastQueuedQuestionId);
        Assert.Equal(0, shorts.AdvanceCalls);
    }

    [Fact]
    public async Task ReusesIdempotentSubmission()
    {
        await using var db = CreateDb();
        var normalizer = new StubNormalizer(raw => Brief(
            "Como a internet atravessa os oceanos?",
            raw));
        var service = CreateService(db, normalizer: normalizer);
        var key = Guid.NewGuid();
        var request = Request(
            "Cabos submarinos de internet",
            idempotencyKey: key);

        var first = await service.CreateAsync(request, default);
        var second = await service.CreateAsync(request, default);

        Assert.Equal(first.QuestionId, second.QuestionId);
        Assert.Equal(1, normalizer.Calls);
        Assert.Equal(1, await db.Questions.CountAsync());
    }

    [Fact]
    public async Task RecordsProviderFailureWithoutLosingInput()
    {
        await using var db = CreateDb();
        var service = CreateService(
            db,
            normalizer: new ThrowingNormalizer(
                new ProviderException("Provedor indisponível.")));

        var result = await service.CreateAsync(
            Request("Uma ideia que precisa ser preservada"),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.Equal(QuestionStatus.Failed, result.Status);
        Assert.Equal(
            "Uma ideia que precisa ser preservada",
            question.RawInput);
        Assert.Equal("Provedor indisponível.", question.ProcessingError);
    }

    [Fact]
    public async Task RetriesIdeaThatWasLeftAnalyzing()
    {
        await using var db = CreateDb();
        var question = new Question
        {
            Source = ContentSource.Manual,
            RawInput = "Como a internet atravessa o oceano?",
            Text = "Como a internet atravessa o oceano?",
            NormalizedText = "como a internet atravessa o oceano",
            Status = QuestionStatus.Analyzing,
            CharacterId = DefaultCharacters.InaeId
        };
        db.Questions.Add(question);
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var result = await service.RetryAnalysisAsync(
            question.Id,
            default);

        Assert.Equal(QuestionStatus.Approved, result.Status);
        Assert.NotNull(question.Embedding);
        Assert.NotNull(question.Cluster);
    }

    [Fact]
    public async Task InterruptedAnalysisBecomesRetryableFailure()
    {
        await using var db = CreateDb();
        var service = CreateService(
            db,
            normalizer: new ThrowingNormalizer(
                new OperationCanceledException("request interrupted")));

        var result = await service.CreateAsync(
            Request("Como funcionam as marés?"),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.Equal(QuestionStatus.Failed, result.Status);
        Assert.Contains("interrompida", question.ProcessingError);
    }

    [Fact]
    public async Task RejectsInvalidStructuredOpenAiResponse()
    {
        var handler = new StubHttpHandler(
            """
            {
              "output_text": "{\"normalizedQuestion\":\"\"}",
              "usage": { "input_tokens": 3, "output_tokens": 2 }
            }
            """);
        var provider = new OpenAiContentIdeaNormalizationProvider(
            new HttpClient(handler)
            {
                BaseAddress = new Uri("https://api.openai.test/v1/")
            },
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions { ApiKey = "test-key" }
            }),
            Options.Create(new ManualContentIdeasOptions()),
            Options.Create(new ShortsOptions()));

        var exception = await Assert.ThrowsAsync<ProviderException>(() =>
            provider.NormalizeAsync(
                new ContentIdeaNormalizationRequest("Buracos negros"),
                default));

        Assert.Contains("briefing inválido", exception.UserMessage);
    }

    [Fact]
    public async Task OpenAiBriefUsesConfiguredShortDurationRange()
    {
        var handler = new StubHttpHandler(
            """
            {
              "output_text": "{\"normalizedQuestion\":\"Como a internet atravessa o oceano?\",\"provisionalTitle\":\"A internet no fundo do mar\",\"subject\":\"Cabos submarinos\",\"category\":\"Tecnologia\",\"approach\":\"Explicar os cabos de fibra óptica.\",\"hook\":\"A maior parte da internet passa sob o oceano.\",\"mainPoints\":[\"cabos\",\"fibra\"],\"keywords\":[\"internet\"],\"suggestedDurationSeconds\":45,\"complexity\":\"básico\",\"searchTerms\":[\"cabos submarinos\"]}",
              "usage": { "input_tokens": 30, "output_tokens": 20 }
            }
            """);
        var provider = new OpenAiContentIdeaNormalizationProvider(
            new HttpClient(handler)
            {
                BaseAddress = new Uri("https://api.openai.test/v1/")
            },
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions { ApiKey = "test-key" }
            }),
            Options.Create(new ManualContentIdeasOptions()),
            Options.Create(new ShortsOptions
            {
                TargetSceneCount = 6,
                MinSceneDurationSeconds = 5,
                MaxSceneDurationSeconds = 9
            }));

        var result = await provider.NormalizeAsync(
            new ContentIdeaNormalizationRequest("Cabos submarinos"),
            default);

        Assert.Equal(45, result.Brief.SuggestedDurationSeconds);
        Assert.Contains(
            "\"minimum\":30",
            handler.RequestBody,
            StringComparison.Ordinal);
        Assert.Contains(
            "\"maximum\":54",
            handler.RequestBody,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AlternativeApproachApprovesDuplicateSeparately()
    {
        await using var db = CreateDb();
        await AddExistingQuestionAsync(
            db,
            ContentSource.Manual,
            QuestionStatus.Answered,
            publishedUrl: "https://youtube.test/old");
        var normalizer = new StubNormalizer(
            raw => Brief(
                "Por que não sentimos a Terra girar?",
                raw),
            alternativeApproach: "Comparar com uma pessoa dentro de um avião.");
        var service = CreateService(db, normalizer: normalizer);
        var created = await service.CreateAsync(
            Request("Por que não sentimos a Terra girar?"),
            default);

        var alternative = await service.GenerateAlternativeApproachAsync(
            created.QuestionId,
            default);
        var question = await db.Questions
            .Include(item => item.Cluster)
            .SingleAsync(item => item.Id == created.QuestionId);

        Assert.Equal(QuestionStatus.Approved, alternative.Status);
        Assert.True(question.HasDifferentApproach);
        Assert.Contains("avião", question.Approach);
        Assert.Equal(QuestionClusterStatus.Ready, question.Cluster!.Status);
    }

    [Fact]
    public async Task DefersEditorialAnalysisAndPreservesRequestedFormat()
    {
        await using var db = CreateDb();
        var normalizer = new StubNormalizer(raw => Brief(
            "Como funcionam os cabos submarinos?",
            raw));
        var service = CreateService(db, normalizer: normalizer);

        var result = await service.CreateAsync(
            Request(
                "Como funcionam os cabos submarinos?",
                kind: ProjectKind.LongForm,
                source: ContentSource.EditorialQueue,
                rejectDuplicates: true,
                deferAnalysis: true),
            default);

        var question = await db.Questions.SingleAsync();
        Assert.NotEqual(Guid.Empty, result.QuestionId);
        Assert.Equal(QuestionStatus.Analyzing, question.Status);
        Assert.Equal(ContentSource.EditorialQueue, question.Source);
        Assert.Equal(ProjectKind.LongForm, question.TargetKind);
        Assert.Equal(0, normalizer.Calls);
        Assert.Null(question.Embedding);
    }

    [Fact]
    public async Task RejectsEditorialQuestionAlreadyKnownByAnotherPipeline()
    {
        await using var db = CreateDb();
        await AddExistingQuestionAsync(
            db,
            ContentSource.YouTubeComment,
            QuestionStatus.Answered);
        var normalizer = new StubNormalizer(raw => Brief(raw, raw));
        var service = CreateService(db, normalizer: normalizer);

        var result = await service.CreateAsync(
            Request(
                "Por que não sentimos a Terra girando?",
                source: ContentSource.EditorialQueue,
                rejectDuplicates: true,
                deferAnalysis: true),
            default);

        Assert.Equal(Guid.Empty, result.QuestionId);
        Assert.Equal(QuestionStatus.Duplicate, result.Status);
        Assert.Equal(1, await db.Questions.CountAsync());
        Assert.Equal(0, normalizer.Calls);
    }

    [Fact]
    public async Task PendingEditorialAnalysisBlocksSemanticDuplicate()
    {
        await using var db = CreateDb();
        await AddExistingQuestionAsync(
            db,
            ContentSource.Manual,
            QuestionStatus.Answered);
        var service = CreateService(
            db,
            normalizer: new StubNormalizer(raw => Brief(
                "O que explica nossa percepção do movimento terrestre?",
                raw)));
        var created = await service.CreateAsync(
            Request(
                "Movimento planetário observado por passageiros",
                source: ContentSource.EditorialQueue,
                rejectDuplicates: true,
                deferAnalysis: true),
            default);

        Assert.Equal(
            1,
            await service.AnalyzePendingEditorialQuestionsAsync(10, default));

        var question = await db.Questions
            .Include(item => item.Cluster)
            .SingleAsync(item => item.Id == created.QuestionId);
        Assert.Equal(QuestionStatus.Duplicate, question.Status);
        Assert.NotNull(question.DuplicateOfQuestionId);
        Assert.Equal(QuestionClusterStatus.Review, question.Cluster!.Status);
    }

    [Fact]
    public async Task RejectsEditorialQuestionSimilarToDirectProject()
    {
        await using var db = CreateDb();
        db.Projects.Add(new VideoProject
        {
            Title = "Cabos submarinos",
            OriginalQuestion =
                "Como a internet atravessa o oceano por cabos submarinos?"
        });
        await db.SaveChangesAsync();
        var service = CreateService(db);

        var result = await service.CreateAsync(
            Request(
                "Por cabos submarinos como a internet atravessa o oceano?",
                source: ContentSource.EditorialQueue,
                rejectDuplicates: true,
                deferAnalysis: true),
            default);

        Assert.Equal(Guid.Empty, result.QuestionId);
        Assert.Contains("projeto", result.Message);
        Assert.Empty(db.Questions);
    }

    private static ManualContentIdeaService CreateService(
        VideoMakerDbContext db,
        IContentIdeaNormalizationProvider? normalizer = null,
        ICharacterService? characters = null,
        IShortsAutomationService? shorts = null) =>
        new(
            db,
            normalizer ?? new StubNormalizer(raw => Brief(
                raw.EndsWith('?') ? raw : $"Como funciona {raw}?",
                raw)),
            new StubEmbeddingProvider(),
            characters ?? new StubCharacterService(),
            shorts ?? new StubShortsAutomation(),
            Options.Create(new ManualContentIdeasOptions
            {
                Enabled = true,
                AutoApprove = true,
                DuplicateSimilarityThreshold = .90
            }),
            Options.Create(new ShortsOptions()),
            NullLogger<ManualContentIdeaService>.Instance);

    private static CreateManualContentIdeaRequest Request(
        string idea,
        Guid? characterId = null,
        ContentPriority priority = ContentPriority.Normal,
        bool generateNow = false,
        Guid? idempotencyKey = null,
        ProjectKind kind = ProjectKind.YouTubeShort,
        ContentSource source = ContentSource.Manual,
        bool rejectDuplicates = false,
        bool deferAnalysis = false) =>
        new(
            idea,
            characterId,
            priority,
            generateNow,
            idempotencyKey ?? Guid.NewGuid(),
            "admin@test",
            kind,
            source,
            rejectDuplicates,
            deferAnalysis);

    private static ContentIdeaNormalizationResult Brief(
        string normalizedQuestion,
        string raw,
        string approach = "Explicar com um exemplo concreto.",
        int suggestedDurationSeconds = 45) =>
        new(
            new ManualContentIdeaBrief
            {
                NormalizedQuestion = normalizedQuestion,
                ProvisionalTitle = normalizedQuestion.TrimEnd('?'),
                Subject = raw,
                Category = "Ciência",
                Approach = approach,
                Hook = "Há um detalhe que muda a explicação.",
                MainPoints = ["Conceito", "Causa", "Exemplo"],
                Keywords = ["ciência", raw],
                SuggestedDurationSeconds = suggestedDurationSeconds,
                Complexity = "básico",
                SearchTerms = [raw]
            },
            "Fake",
            "fake-normalizer",
            12,
            20);

    private static async Task<Question> AddExistingQuestionAsync(
        VideoMakerDbContext db,
        ContentSource source,
        QuestionStatus status,
        string? publishedUrl = null)
    {
        var cluster = new QuestionCluster
        {
            ConsolidatedQuestion =
                "Por que não sentimos a Terra girando?",
            PeopleCount = 1,
            Status = publishedUrl is null
                ? QuestionClusterStatus.Ready
                : QuestionClusterStatus.Published
        };
        var question = new Question
        {
            Cluster = cluster,
            Source = source,
            RawInput = "Por que não sentimos a Terra girando?",
            Text = "Por que não sentimos a Terra girando?",
            NormalizedText = "por que nao sentimos a terra girando",
            Status = status,
            Approach = "Explicação por movimento uniforme."
        };
        question.Embedding = new Embedding
        {
            Question = question,
            Provider = "Fake",
            Model = "fake-embedding",
            Dimensions = 3,
            Values = new Vector(new[] { 1f, 0f, 0f })
        };
        if (publishedUrl is not null)
        {
            var video = new GeneratedVideo
            {
                QuestionCluster = cluster,
                Status = GeneratedVideoStatus.Published
            };
            video.Publications.Add(new Publication
            {
                GeneratedVideo = video,
                ExternalVideoId = Guid.NewGuid().ToString("N"),
                Url = publishedUrl,
                PublishedAt = DateTimeOffset.UtcNow
            });
            cluster.GeneratedVideos.Add(video);
        }

        db.Questions.Add(question);
        await db.SaveChangesAsync();
        return question;
    }

    private static VideoMakerDbContext CreateDb()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new VideoMakerDbContext(options);
    }

    private sealed class StubNormalizer(
        Func<string, ContentIdeaNormalizationResult> factory,
        string? alternativeApproach = null)
        : IContentIdeaNormalizationProvider
    {
        public int Calls { get; private set; }

        public Task<ContentIdeaNormalizationResult> NormalizeAsync(
            ContentIdeaNormalizationRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            var result = factory(request.RawInput);
            if (request.GenerateAlternativeApproach &&
                alternativeApproach is not null)
            {
                result.Brief.Approach = alternativeApproach;
            }

            return Task.FromResult(result);
        }
    }

    private sealed class ThrowingNormalizer(Exception exception)
        : IContentIdeaNormalizationProvider
    {
        public Task<ContentIdeaNormalizationResult> NormalizeAsync(
            ContentIdeaNormalizationRequest request,
            CancellationToken cancellationToken) =>
            Task.FromException<ContentIdeaNormalizationResult>(exception);
    }

    private sealed class StubEmbeddingProvider : IEmbeddingProvider
    {
        public string ProviderName => "Fake";

        public Task<EmbeddingGenerationResult> GenerateAsync(
            string text,
            CancellationToken cancellationToken) =>
            Task.FromResult(new EmbeddingGenerationResult(
                "Fake",
                "fake-embedding",
                new Vector(new[] { 1f, 0f, 0f }),
                4,
                .000001m));
    }

    private sealed class StubCharacterService : ICharacterService
    {
        public Task<Character> ResolveAsync(
            Guid? characterId,
            CancellationToken cancellationToken) =>
            Task.FromResult(new Character
            {
                Id = characterId ?? DefaultCharacters.InaeId,
                Name = characterId.HasValue ? "Selecionada" : "Inaê",
                IsDefault = !characterId.HasValue,
                IsActive = true
            });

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

    private sealed class StubShortsAutomation : IShortsAutomationService
    {
        public Guid? LastQueuedQuestionId { get; private set; }
        public int AdvanceCalls { get; private set; }

        public Task<bool> QueueQuestionAsync(
            Guid questionId,
            CancellationToken cancellationToken)
        {
            LastQueuedQuestionId = questionId;
            return Task.FromResult(true);
        }

        public Task<int> AdvanceJobsAsync(
            CancellationToken cancellationToken)
        {
            AdvanceCalls++;
            return Task.FromResult(1);
        }

        public Task<int> ImportCommentsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<int> ProcessCommentsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<int> QueueTopQuestionsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<int> QueueEditorialQuestionsAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task<ShortsCycleResult> RunCycleAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(new ShortsCycleResult(0, 0, 0, 0));
    }

    private sealed class StubHttpHandler(string json) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(
                cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}

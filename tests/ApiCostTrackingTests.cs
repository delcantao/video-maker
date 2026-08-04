using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class ApiCostTrackingTests
{
    [Fact]
    public void OpenAiCalculatorSeparatesCachedInputAndOutputTokens()
    {
        var usage = new VideoApiUsage
        {
            InputTokens = 1_000,
            CachedInputTokens = 400,
            OutputTokens = 200
        };
        var price = new ApiPrice
        {
            InputTokenPricePerMillion = 2m,
            CachedInputTokenPricePerMillion = .5m,
            OutputTokenPricePerMillion = 8m
        };

        var result = new OpenAiCostCalculator().Calculate(usage, price);

        Assert.Equal(.003m, result.EstimatedCost);
        Assert.Equal(.003m, result.MarginalCost);
        Assert.Equal(.003m, result.AllocatedCost);
    }

    [Fact]
    public void OpenAiCalculatorKeepsCostUnknownWhenRequiredPriceIsMissing()
    {
        var usage = new VideoApiUsage
        {
            InputTokens = 100,
            OutputTokens = 50
        };
        var price = new ApiPrice
        {
            InputTokenPricePerMillion = 1m
        };

        var result = new OpenAiCostCalculator().Calculate(usage, price);

        Assert.Null(result.EstimatedCost);
    }

    [Fact]
    public void ElevenLabsCalculatorSeparatesAllocatedAndMarginalCost()
    {
        var usage = new VideoApiUsage
        {
            CreditsUsed = 100m,
            OverageUnits = 10m
        };
        var price = new ApiPrice
        {
            SubscriptionPrice = 10m,
            IncludedUnits = 1_000m,
            OverageUnitPrice = .02m
        };

        var result = new ElevenLabsCostCalculator().Calculate(usage, price);

        Assert.Equal(1m, result.EstimatedCost);
        Assert.Equal(.2m, result.MarginalCost);
        Assert.Equal(1m, result.AllocatedCost);
    }

    [Fact]
    public void CreditAndSecondCalculatorsUseProviderSpecificUnits()
    {
        var vidu = new ViduCostCalculator().Calculate(
            new VideoApiUsage { CreditsUsed = 4m },
            new ApiPrice { UnitPrice = .25m });
        var veo = new GoogleVeoCostCalculator().Calculate(
            new VideoApiUsage
            {
                GeneratedSeconds = 8m,
                GeneratedItems = 2
            },
            new ApiPrice { UnitPrice = .1m });

        Assert.Equal(1m, vidu.EstimatedCost);
        Assert.Equal(1.6m, veo.EstimatedCost);
    }

    [Fact]
    public async Task TrackerUsesHistoricalPriceAndCompletesIdempotently()
    {
        await using var db = CreateDbContext();
        var project = new VideoProject
        {
            Title = "Teste",
            OriginalQuestion = "Quanto custa?"
        };
        db.Projects.Add(project);
        db.ApiPrices.Add(new ApiPrice
        {
            Provider = ApiProviders.OpenAi,
            Model = "test-model",
            Operation = ApiOperations.GenerateScript,
            Unit = "million_tokens",
            Currency = "USD",
            InputTokenPricePerMillion = 2m,
            CachedInputTokenPricePerMillion = .5m,
            OutputTokenPricePerMillion = 8m,
            EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        db.ApiPrices.Add(new ApiPrice
        {
            Provider = ApiProviders.OpenAi,
            Model = "test-model",
            Operation = ApiOperations.GenerateScript,
            Unit = "million_tokens",
            Currency = "USD",
            InputTokenPricePerMillion = 200m,
            CachedInputTokenPricePerMillion = 50m,
            OutputTokenPricePerMillion = 800m,
            EffectiveFrom = DateTimeOffset.UtcNow.AddDays(1)
        });
        await db.SaveChangesAsync();
        var tracker = CreateTracker(db);
        var usageId = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                null,
                ApiProviders.OpenAi,
                ApiOperations.GenerateScript,
                "test-model"),
            CancellationToken.None);

        await tracker.CompleteAsync(
            usageId,
            new ApiUsageCompletion
            {
                ProviderRequestId = "request-1",
                InputTokens = 1_000,
                CachedInputTokens = 400,
                OutputTokens = 200
            },
            CancellationToken.None);
        await tracker.CompleteAsync(
            usageId,
            new ApiUsageCompletion
            {
                ProviderRequestId = "request-changed",
                InputTokens = 999_999
            },
            CancellationToken.None);

        var usage = await db.VideoApiUsages.SingleAsync();
        Assert.Equal(ApiUsageStatus.Completed, usage.Status);
        Assert.Equal("request-1", usage.ProviderRequestId);
        Assert.Equal(.003m, usage.EstimatedCost);
        Assert.NotNull(usage.PriceVersionId);
    }

    [Fact]
    public async Task TrackerUsesOpenAiAliasPriceForDatedSnapshot()
    {
        await using var db = CreateDbContext();
        var project = new VideoProject
        {
            Title = "Teste",
            OriginalQuestion = "Quanto custa?"
        };
        db.Projects.Add(project);
        db.ApiPrices.Add(new ApiPrice
        {
            Provider = ApiProviders.OpenAi,
            Model = "gpt-5-nano",
            Operation = ApiOperations.GenerateThumbnailTitle,
            Unit = "million_tokens",
            Currency = "USD",
            InputTokenPricePerMillion = .05m,
            CachedInputTokenPricePerMillion = .005m,
            OutputTokenPricePerMillion = .4m,
            EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        var tracker = CreateTracker(db);
        var usageId = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                null,
                ApiProviders.OpenAi,
                ApiOperations.GenerateThumbnailTitle,
                "gpt-5-nano"),
            CancellationToken.None);

        await tracker.CompleteAsync(
            usageId,
            new ApiUsageCompletion
            {
                Model = "gpt-5-nano-2025-08-07",
                InputTokens = 1_000,
                OutputTokens = 500
            },
            CancellationToken.None);

        var usage = await db.VideoApiUsages.SingleAsync();
        Assert.Equal(.00025m, usage.EstimatedCost);
        Assert.NotNull(usage.PriceVersionId);
    }

    [Fact]
    public async Task FailedCallCanRetainMeasuredCharge()
    {
        await using var db = CreateDbContext();
        var project = new VideoProject
        {
            Title = "Teste",
            OriginalQuestion = "Quanto custa?"
        };
        db.Projects.Add(project);
        db.ApiPrices.Add(new ApiPrice
        {
            Provider = ApiProviders.Vidu,
            Model = "test-video",
            Operation = ApiOperations.TextToVideo,
            Unit = "credit",
            UnitPrice = .25m,
            Currency = "USD",
            EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        var tracker = CreateTracker(db);
        var usageId = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                null,
                ApiProviders.Vidu,
                ApiOperations.TextToVideo,
                "test-video"),
            CancellationToken.None);

        await tracker.FailAsync(
            usageId,
            "download_failed",
            "A geração foi cobrada, mas o download falhou.",
            new ApiUsageCompletion
            {
                ProviderTaskId = "charged-task",
                CreditsUsed = 4
            },
            CancellationToken.None);

        var usage = await db.VideoApiUsages.SingleAsync();
        Assert.Equal(ApiUsageStatus.Failed, usage.Status);
        Assert.Equal(1m, usage.EstimatedCost);
        Assert.Equal(ApiCostStatus.Estimated, usage.CostStatus);
    }

    [Fact]
    public async Task GoogleTtsUsesBillableCharacterPrice()
    {
        await using var db = CreateDbContext();
        var project = new VideoProject
        {
            Title = "Teste",
            OriginalQuestion = "Quanto custa?"
        };
        db.Projects.Add(project);
        db.ApiPrices.Add(new ApiPrice
        {
            Provider = ApiProviders.GoogleTts,
            Model = "Neural2",
            Operation = ApiOperations.TextToSpeech,
            Unit = "character",
            UnitPrice = .000016m,
            Currency = "USD",
            EffectiveFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();
        var tracker = CreateTracker(db);
        var usageId = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                null,
                ApiProviders.GoogleTts,
                ApiOperations.TextToSpeech,
                "Neural2"),
            CancellationToken.None);

        await tracker.CompleteAsync(
            usageId,
            new ApiUsageCompletion
            {
                CreditsUsed = 1_000
            },
            CancellationToken.None);

        var usage = await db.VideoApiUsages.SingleAsync();
        Assert.Equal(.016m, usage.EstimatedCost);
        Assert.Equal(ApiCostStatus.Estimated, usage.CostStatus);
    }

    [Fact]
    public async Task SummaryIncludesFailuresRegenerationsAndUnknownPrices()
    {
        await using var db = CreateDbContext();
        var project = new VideoProject
        {
            Title = "Teste",
            OriginalQuestion = "Quanto custa?"
        };
        var scene = new Scene
        {
            ProjectId = project.Id,
            Order = 1,
            Narration = "Teste"
        };
        project.Scenes.Add(scene);
        db.Projects.Add(project);
        await db.SaveChangesAsync();
        var tracker = CreateTracker(db);

        var first = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                scene.Id,
                ApiProviders.Vidu,
                ApiOperations.TextToVideo,
                "missing-price",
                1),
            CancellationToken.None);
        await tracker.FailAsync(
            first,
            "provider_error",
            "Falha segura",
            new ApiUsageCompletion
            {
                ProviderTaskId = "task-1",
                CreditsUsed = 2
            },
            CancellationToken.None);
        var second = await tracker.StartAsync(
            new ApiUsageStart(
                project.Id,
                scene.Id,
                ApiProviders.Vidu,
                ApiOperations.TextToVideo,
                "missing-price",
                2),
            CancellationToken.None);
        await tracker.CompleteAsync(
            second,
            new ApiUsageCompletion
            {
                ProviderTaskId = "task-2",
                CreditsUsed = 3
            },
            CancellationToken.None);

        var summary = await tracker.GetVideoSummaryAsync(
            project.Id,
            CancellationToken.None);

        Assert.Equal(2, summary.Calls);
        Assert.Equal(1, summary.FailedCalls);
        Assert.Equal(1, summary.Regenerations);
        Assert.Equal(2, summary.UnknownCostCalls);
        Assert.Single(summary.Providers);
    }

    [Fact]
    public async Task ProjectWithoutUsageReturnsZeroSummary()
    {
        await using var db = CreateDbContext();
        var tracker = CreateTracker(db);
        var videoId = Guid.NewGuid();

        var summary = await tracker.GetVideoSummaryAsync(
            videoId,
            CancellationToken.None);

        Assert.Equal(videoId, summary.VideoId);
        Assert.Equal(0, summary.Calls);
        Assert.Equal(0m, summary.EstimatedCost);
    }

    private static VideoApiUsageTracker CreateTracker(
        VideoMakerDbContext db)
    {
        IApiCostCalculator[] calculators =
        [
            new OpenAiCostCalculator(),
            new ElevenLabsCostCalculator(),
            new GoogleTtsCostCalculator(),
            new ViduCostCalculator(),
            new GoogleVeoCostCalculator()
        ];
        return new VideoApiUsageTracker(
            db,
            new ApiCostCalculatorResolver(calculators),
            NullLogger<VideoApiUsageTracker>.Instance);
    }

    private static VideoMakerDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new VideoMakerDbContext(options);
    }
}

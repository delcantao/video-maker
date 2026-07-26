using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Providers.Images;

namespace VideoMaker.Tests;

public sealed class ProviderSelectionTests
{
    [Fact]
    public void RegistersFakeProvidersIndependently()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Video:Provider"] = "Fake",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<FakeTextGenerationService>(
            scope.ServiceProvider.GetRequiredService<ITextGenerationService>());
        Assert.IsType<FakeTextToSpeechService>(
            scope.ServiceProvider.GetRequiredService<ITextToSpeechService>());
        Assert.IsType<FakeVideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
        Assert.IsType<FakeImageGenerationService>(
            scope.ServiceProvider.GetRequiredService<IImageGenerationService>());
    }

    [Fact]
    public void RegistersOpenAiWithoutRequiringInactiveRealProviders()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "OpenAI",
            ["AiProviders:Text:Model"] = "gpt-5.6",
            ["AiProviders:Text:ApiKey"] = "test-only",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Video:Provider"] = "Fake",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<OpenAiTextGenerationService>(
            scope.ServiceProvider.GetRequiredService<ITextGenerationService>());
        Assert.IsType<FakeTextToSpeechService>(
            scope.ServiceProvider.GetRequiredService<ITextToSpeechService>());
        Assert.IsType<FakeVideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
    }

    [Fact]
    public void RegistersAllRealProviders()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "OpenAI",
            ["AiProviders:Text:Model"] = "gpt-5.6",
            ["AiProviders:Text:ApiKey"] = "test-only",
            ["AiProviders:Speech:Provider"] = "ElevenLabs",
            ["AiProviders:Speech:Model"] = "eleven_v3",
            ["AiProviders:Speech:ApiKey"] = "test-only",
            ["AiProviders:Speech:VoiceId"] = "test-only",
            ["AiProviders:Video:Provider"] = "GoogleVeo",
            ["AiProviders:Video:Model"] = "veo-3.1-generate-001",
            ["AiProviders:Video:GoogleProjectId"] = "test-only",
            ["AiProviders:Video:Location"] = "us-central1",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<OpenAiTextGenerationService>(
            scope.ServiceProvider.GetRequiredService<ITextGenerationService>());
        Assert.IsType<ElevenLabsTextToSpeechService>(
            scope.ServiceProvider.GetRequiredService<ITextToSpeechService>());
        Assert.IsType<GoogleVeoVideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
        Assert.IsType<FakeImageGenerationService>(
            scope.ServiceProvider.GetRequiredService<IImageGenerationService>());
    }

    [Fact]
    public void RegistersStockMediaAsVisualProviderWithoutRemovingAiProviders()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Video:Provider"] = "StockMedia",
            ["AiProviders:Image:Provider"] = "StockMedia"
        });

        using var scope = services.CreateScope();
        Assert.IsType<StockMediaVideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
        Assert.IsType<StockMediaImageGenerationService>(
            scope.ServiceProvider.GetRequiredService<IImageGenerationService>());
    }

    [Fact]
    public void RegistersViduQ2WithoutRequiringGoogleCredentials()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Video:Provider"] = "ViduQ2",
            ["AiProviders:Video:Model"] = "viduq2",
            ["AiProviders:Video:ImageToVideoModel"] = "viduq2-turbo",
            ["AiProviders:Video:ApiKey"] = "test-only",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<ViduQ2VideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
    }

    [Fact]
    public void RegistersThumbnailTextProviderIndependentlyFromMainTextProvider()
    {
        using var services = BuildServices(
            new Dictionary<string, string?>
            {
                ["AiProviders:Text:Provider"] = "Fake",
                ["AiProviders:Speech:Provider"] = "Fake",
                ["AiProviders:Video:Provider"] = "Fake",
                ["AiProviders:Image:Provider"] = "Fake",
                ["Thumbnail:Text:Provider"] = "OpenAI",
                ["Thumbnail:Text:Model"] = "gpt-5-nano",
                ["Thumbnail:Text:ApiKey"] = "thumbnail-key",
                ["Thumbnail:Background:Provider"] = "Fake"
            },
            addThumbnails: true);

        using var scope = services.CreateScope();
        Assert.IsType<FakeTextGenerationService>(
            scope.ServiceProvider.GetRequiredService<ITextGenerationService>());
        Assert.IsType<OpenAiThumbnailBriefGenerationService>(
            scope.ServiceProvider.GetRequiredService<
                IThumbnailBriefGenerationService>());
        Assert.IsType<FakeThumbnailBackgroundGenerationService>(
            scope.ServiceProvider.GetRequiredService<
                IThumbnailBackgroundGenerationService>());
    }

    [Fact]
    public void RejectsMissingConfigurationOnlyForActiveProvider()
    {
        var options = new AiProviderOptions
        {
            Text = new TextProviderOptions
            {
                Provider = "OpenAI",
                Model = "gpt-5.6",
                ApiKey = ""
            }
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateActiveProviders(options));

        Assert.Equal("A chave da OpenAI não foi configurada.", error.Message);
        Assert.DoesNotContain("test-only", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void RejectsMissingViduKeyOnlyWhenViduIsActive()
    {
        var options = new AiProviderOptions
        {
            Video = new VideoProviderOptions
            {
                Provider = "ViduQ2",
                Model = "viduq2",
                ImageToVideoModel = "viduq2-turbo",
                ApiKey = ""
            }
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateActiveProviders(options));

        Assert.Equal(
            "A chave da API do Vidu não foi configurada.",
            error.Message);
    }

    [Fact]
    public void RejectsImpossibleSceneGenerationConfiguration()
    {
        var options = new SceneGenerationOptions
        {
            DesiredProjectDurationSeconds = 40,
            TargetSceneCount = 10,
            MinSceneDurationSeconds = 5,
            MaxSceneDurationSeconds = 8
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateSceneGeneration(options));

        Assert.Contains("entre 50 e 80 segundos", error.Message);
    }

    private static ServiceProvider BuildServices(
        IReadOnlyDictionary<string, string?> settings,
        bool addThumbnails = false)
    {
        var storageRoot = Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(settings)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<AssetStorageOptions>(options =>
            options.RootPath = storageRoot);
        services.AddSingleton<LocalFileStorage>();
        services.AddSingleton<IStockMediaService, EmptyStockMediaService>();
        services.AddAiProviders(configuration);
        if (addThumbnails)
        {
            services.AddThumbnails(configuration);
        }

        return services.BuildServiceProvider();
    }

    private sealed class EmptyStockMediaService : IStockMediaService
    {
        public Task<StockMediaAsset?> FindMediaAsync(
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StockMediaAsset?>(null);
    }
}

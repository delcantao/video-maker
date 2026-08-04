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
            ["AiVideoGeneration:Enabled"] = "true",
            ["AiVideoGeneration:Provider"] = "Fake",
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
            ["AiVideoGeneration:Enabled"] = "true",
            ["AiVideoGeneration:Provider"] = "Fake",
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
            ["AiVideoGeneration:Enabled"] = "true",
            ["AiVideoGeneration:Provider"] = "GoogleVeo",
            ["AiVideoGeneration:Model"] = "veo-3.1-generate-001",
            ["AiVideoGeneration:GoogleProjectId"] = "test-only",
            ["AiVideoGeneration:Location"] = "us-central1",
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
    public void RegistersGoogleTtsWithoutRequiringElevenLabsKey()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "GoogleTTS",
            ["AiProviders:Speech:Model"] = "Neural2",
            ["AiProviders:Speech:VoiceId"] = "pt-BR-Neural2-A",
            ["AiProviders:Speech:LanguageCode"] = "pt-BR",
            ["AiVideoGeneration:Enabled"] = "false",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<GoogleTextToSpeechService>(
            scope.ServiceProvider.GetRequiredService<ITextToSpeechService>());
    }

    [Fact]
    public void RegistersStockMediaAsVisualProviderWithoutRemovingAiProviders()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Image:Provider"] = "StockMedia",
            ["AiVideoGeneration:Enabled"] = "true",
            ["AiVideoGeneration:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<FakeVideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
        Assert.IsType<StockMediaImageGenerationService>(
            scope.ServiceProvider.GetRequiredService<IImageGenerationService>());
    }

    [Fact]
    public void DisabledAiVideoDoesNotFallBackToStockMedia()
    {
        using var services = BuildServices(new Dictionary<string, string?>
        {
            ["AiProviders:Text:Provider"] = "Fake",
            ["AiProviders:Speech:Provider"] = "Fake",
            ["AiProviders:Image:Provider"] = "StockMedia",
            ["AiVideoGeneration:Enabled"] = "false"
        });

        using var scope = services.CreateScope();
        Assert.IsType<DisabledAiVideoGenerationService>(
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
            ["AiVideoGeneration:Enabled"] = "true",
            ["AiVideoGeneration:Provider"] = "ViduQ2",
            ["AiVideoGeneration:Model"] = "viduq2",
            ["AiVideoGeneration:ImageToVideoModel"] = "viduq2-turbo",
            ["AiVideoGeneration:ApiKey"] = "test-only",
            ["AiProviders:Image:Provider"] = "Fake"
        });

        using var scope = services.CreateScope();
        Assert.IsType<ViduQ2VideoGenerationService>(
            scope.ServiceProvider.GetRequiredService<IVideoGenerationService>());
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
        var options = new AiVideoGenerationOptions
        {
            Enabled = true,
            Provider = "ViduQ2",
            Model = "viduq2",
            ImageToVideoModel = "viduq2-turbo",
            ApiKey = ""
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateAiVideoGeneration(options));

        Assert.Equal(
            "A chave da API do Vidu não foi configurada.",
            error.Message);
    }

    [Fact]
    public void RejectsNegativeAiVideoProjectLimit()
    {
        var options = new AiVideoGenerationOptions
        {
            Enabled = false,
            MaxVideosPerProject = -1
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateAiVideoGeneration(options));

        Assert.Equal(
            "AiVideoGeneration:MaxVideosPerProject não pode ser negativo.",
            error.Message);
    }

    [Fact]
    public void AllowsStockImageAnimationToWaitForViduCredentials()
    {
        var stockMedia = new StockMediaOptions
        {
            ImageFallbackAnimation = new()
            {
                Enabled = true,
                Provider = "ViduQ2"
            }
        };
        var aiVideo = new AiVideoGenerationOptions
        {
            Enabled = false,
            Provider = "ViduQ2",
            ApiKey = ""
        };

        ServiceRegistration.ValidateStockMediaImageFallbackAnimation(
            stockMedia,
            aiVideo);
    }

    [Fact]
    public void RejectsUnknownStockImageAnimationProvider()
    {
        var stockMedia = new StockMediaOptions
        {
            ImageFallbackAnimation = new()
            {
                Enabled = true,
                Provider = "Unknown"
            }
        };

        var error = Assert.Throws<InvalidOperationException>(() =>
            ServiceRegistration.ValidateStockMediaImageFallbackAnimation(
                stockMedia,
                new AiVideoGenerationOptions()));

        Assert.Contains(
            "ImageFallbackAnimation:Provider deve ser ViduQ2",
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

    [Fact]
    public void FastCadenceDefaultsRemainMathematicallyValid()
    {
        var scenes = new SceneGenerationOptions();

        ServiceRegistration.ValidateSceneGeneration(scenes);
        ServiceRegistration.ValidateScriptGeneration(
            new ScriptGenerationOptions());

        Assert.Equal(60, scenes.DesiredProjectDurationSeconds);
        Assert.Equal(12, scenes.TargetSceneCount);
        Assert.Equal(3, scenes.MinSceneDurationSeconds);
        Assert.Equal(6, scenes.MaxSceneDurationSeconds);
        Assert.Equal(0.25, new FfmpegTransitionOptions().DurationSeconds);
    }

    [Fact]
    public void LongFormDefaultsUseSolAndLongerScenes()
    {
        var options = new LongFormGenerationOptions();

        ServiceRegistration.ValidateLongFormGeneration(options);

        Assert.Equal("gpt-5.6-sol", options.TextModel);
        Assert.Equal(15, options.RequestTimeoutMinutes);
        Assert.Equal(8, options.MinSceneDurationSeconds);
        Assert.Equal(10, options.PreferredSceneDurationSeconds);
        Assert.Equal(12, options.MaxSceneDurationSeconds);
        Assert.Equal(75, options.StockMediaTargetPercent);
    }

    [Fact]
    public void RejectsInvalidLongFormSceneProfile()
    {
        var options = new LongFormGenerationOptions
        {
            MinSceneDurationSeconds = 12,
            PreferredSceneDurationSeconds = 10,
            MaxSceneDurationSeconds = 8
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateLongFormGeneration(options));

        Assert.Contains("MinSceneDurationSeconds", error.Message);
    }

    [Fact]
    public void RejectsSpeechSpeedOutsideElevenLabsRange()
    {
        var options = new AiProviderOptions
        {
            Speech = new SpeechProviderOptions
            {
                Provider = "ElevenLabs",
                ApiKey = "test-only",
                VoiceId = "voice",
                Model = "eleven_v3",
                Speed = 1.21
            }
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateActiveProviders(options));

        Assert.Contains("Speed deve ficar entre 0.7 e 1.2", error.Message);
    }

    [Fact]
    public void RejectsGoogleTtsLanguageWithoutRegion()
    {
        var options = new AiProviderOptions
        {
            Speech = new SpeechProviderOptions
            {
                Provider = "GoogleTTS",
                VoiceId = "pt-BR-Neural2-A",
                Model = "Neural2",
                LanguageCode = "pt"
            }
        };

        var error = Assert.Throws<InvalidOperationException>(
            () => ServiceRegistration.ValidateActiveProviders(options));

        Assert.Contains("locale BCP-47", error.Message);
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

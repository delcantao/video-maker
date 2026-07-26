using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Providers.Images;

namespace VideoMaker.Infrastructure;

public static class ServiceRegistration
{
    public static IServiceCollection AddVideoMakerInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("ConnectionStrings:Default não foi configurada.");

        services.AddDbContext<VideoMakerDbContext>(options =>
            options.UseNpgsql(connectionString));
        services.Configure<AssetStorageOptions>(
            configuration.GetSection(AssetStorageOptions.SectionName));
        services.Configure<FfmpegOptions>(
            configuration.GetSection(FfmpegOptions.SectionName));
        services.Configure<WorkerOptions>(
            configuration.GetSection(WorkerOptions.SectionName));
        var sceneGenerationOptions = configuration
            .GetSection(SceneGenerationOptions.SectionName)
            .Get<SceneGenerationOptions>() ?? new SceneGenerationOptions();
        ValidateSceneGeneration(sceneGenerationOptions);
        services.Configure<SceneGenerationOptions>(
            configuration.GetSection(SceneGenerationOptions.SectionName));
        services.AddSingleton<LocalFileStorage>();
        services.AddSingleton<BackgroundMusicPlaylistSelector>();

        services.AddAiProviders(configuration);
        services.AddThumbnails(configuration);
        services.AddStockMedia(configuration);
        services.AddScoped<AbandonedJobRecoveryService>();
        services.AddScoped<IVideoRenderer, FfmpegVideoRenderer>();
        services.AddScoped<IProjectPipeline, ProjectPipeline>();
        return services;
    }

    public static IServiceCollection AddAiProviders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(AiProviderOptions.SectionName)
            .Get<AiProviderOptions>() ?? new AiProviderOptions();
        ValidateActiveProviders(options);
        services.Configure<AiProviderOptions>(
            configuration.GetSection(AiProviderOptions.SectionName));
        services.AddSingleton(ProviderDiagnostics.From(options));

        services.AddHttpClient<OpenAiTextGenerationService>(client =>
        {
            client.BaseAddress = new Uri("https://api.openai.com/v1/");
            client.Timeout = TimeSpan.FromMinutes(2);
        });
        services.AddHttpClient<ElevenLabsTextToSpeechService>(client =>
        {
            client.BaseAddress = new Uri("https://api.elevenlabs.io/v1/");
            client.Timeout = TimeSpan.FromMinutes(2);
        });
        services.AddHttpClient<GoogleVeoVideoGenerationService>(client =>
            client.Timeout = TimeSpan.FromMinutes(2));
        services.AddScoped<StockMediaVideoGenerationService>();
        services.AddScoped<StockMediaImageGenerationService>();

        if (Is(options.Text.Provider, "Fake"))
        {
            services.AddScoped<ITextGenerationService, FakeTextGenerationService>();
        }
        else
        {
            services.AddScoped<ITextGenerationService>(
                provider => provider.GetRequiredService<OpenAiTextGenerationService>());
        }

        if (Is(options.Speech.Provider, "Fake"))
        {
            services.AddScoped<ITextToSpeechService, FakeTextToSpeechService>();
        }
        else
        {
            services.AddScoped<ITextToSpeechService>(
                provider => provider.GetRequiredService<ElevenLabsTextToSpeechService>());
        }

        if (Is(options.Video.Provider, "Fake"))
        {
            services.AddScoped<IVideoGenerationService, FakeVideoGenerationService>();
        }
        else if (Is(options.Video.Provider, "StockMedia"))
        {
            services.AddScoped<IVideoGenerationService>(
                provider => provider.GetRequiredService<StockMediaVideoGenerationService>());
        }
        else
        {
            services.AddScoped<IVideoGenerationService>(
                provider => provider.GetRequiredService<GoogleVeoVideoGenerationService>());
        }

        if (Is(options.Image.Provider, "StockMedia"))
        {
            services.AddScoped<IImageGenerationService>(
                provider => provider.GetRequiredService<StockMediaImageGenerationService>());
        }
        else
        {
            services.AddScoped<IImageGenerationService, FakeImageGenerationService>();
        }
        return services;
    }

    public static IServiceCollection AddThumbnails(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(ThumbnailOptions.SectionName)
            .Get<ThumbnailOptions>() ?? new ThumbnailOptions();
        var aiOptions = configuration
            .GetSection(AiProviderOptions.SectionName)
            .Get<AiProviderOptions>() ?? new AiProviderOptions();
        ValidateThumbnail(options, aiOptions);

        services.Configure<ThumbnailOptions>(
            configuration.GetSection(ThumbnailOptions.SectionName));
        services.AddSingleton(provider => new ThumbnailComposer(
            provider.GetRequiredService<
                Microsoft.Extensions.Options.IOptions<ThumbnailOptions>>().Value));
        services.AddHttpClient<OpenAiThumbnailBackgroundGenerationService>(client =>
        {
            client.BaseAddress = new Uri("https://api.openai.com/v1/");
            client.Timeout = TimeSpan.FromMinutes(3);
        }).RemoveAllLoggers();
        services.AddScoped<FakeThumbnailBackgroundGenerationService>();
        services.AddScoped<IThumbnailBackgroundGenerationService>(provider =>
            options.Background.Provider.Equals(
                "Fake",
                StringComparison.OrdinalIgnoreCase)
                ? provider.GetRequiredService<
                    FakeThumbnailBackgroundGenerationService>()
                : provider.GetRequiredService<
                    OpenAiThumbnailBackgroundGenerationService>());
        services.AddScoped<
            IThumbnailGenerationService,
            ThumbnailGenerationService>();
        return services;
    }

    public static IServiceCollection AddStockMedia(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var stockOptions = configuration
            .GetSection(StockMediaOptions.SectionName)
            .Get<StockMediaOptions>() ?? new StockMediaOptions();
        var pexelsOptions = configuration
            .GetSection(PexelsOptions.SectionName)
            .Get<PexelsOptions>() ?? new PexelsOptions();
        var pixabayOptions = configuration
            .GetSection(PixabayOptions.SectionName)
            .Get<PixabayOptions>() ?? new PixabayOptions();
        ValidateStockMedia(stockOptions, pexelsOptions, pixabayOptions);

        services.Configure<StockMediaOptions>(
            configuration.GetSection(StockMediaOptions.SectionName));
        services.Configure<PexelsOptions>(
            configuration.GetSection(PexelsOptions.SectionName));
        services.Configure<PixabayOptions>(
            configuration.GetSection(PixabayOptions.SectionName));
        services.AddMemoryCache();

        services.AddHttpClient<PexelsStockMediaProvider>(client =>
            client.Timeout = TimeSpan.FromSeconds(30))
            .RemoveAllLoggers();
        services.AddHttpClient<PixabayStockMediaProvider>(client =>
            client.Timeout = TimeSpan.FromSeconds(30))
            .RemoveAllLoggers();
        services.AddHttpClient<StockMediaAssetDownloader>(client =>
            client.Timeout = TimeSpan.FromMinutes(3))
            .RemoveAllLoggers();

        services.AddScoped<IStockMediaProvider>(
            provider => provider.GetRequiredService<PexelsStockMediaProvider>());
        services.AddScoped<IStockMediaProvider>(
            provider => provider.GetRequiredService<PixabayStockMediaProvider>());
        services.AddScoped<IStockMediaProvider, FakeStockMediaProvider>();
        services.AddScoped<IStockMediaAssetDownloader>(
            provider => provider.GetRequiredService<StockMediaAssetDownloader>());
        services.AddScoped<IStockMediaService, StockMediaService>();
        return services;
    }

    public static void ValidateActiveProviders(AiProviderOptions options)
    {
        if (Is(options.Text.Provider, "OpenAI"))
        {
            Require(options.Text.ApiKey, "A chave da OpenAI não foi configurada.");
            Require(options.Text.Model, "O modelo da OpenAI não foi configurado.");
        }
        else if (!Is(options.Text.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de texto desconhecido: {options.Text.Provider}.");
        }

        if (Is(options.Speech.Provider, "ElevenLabs"))
        {
            Require(options.Speech.ApiKey, "A chave do ElevenLabs não foi configurada.");
            Require(options.Speech.VoiceId, "O VoiceId do ElevenLabs não foi configurado.");
            Require(options.Speech.Model, "O modelo do ElevenLabs não foi configurado.");
        }
        else if (!Is(options.Speech.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de voz desconhecido: {options.Speech.Provider}.");
        }

        if (Is(options.Video.Provider, "GoogleVeo"))
        {
            Require(
                options.Video.GoogleProjectId,
                "O GoogleProjectId do Google Veo não foi configurado.");
            Require(options.Video.Location, "A região do Google Veo não foi configurada.");
            Require(options.Video.Model, "O modelo do Google Veo não foi configurado.");
        }
        else if (!Is(options.Video.Provider, "Fake") &&
                 !Is(options.Video.Provider, "StockMedia"))
        {
            throw new InvalidOperationException(
                $"Provedor de vídeo desconhecido: {options.Video.Provider}.");
        }

        if (!Is(options.Image.Provider, "Fake") &&
            !Is(options.Image.Provider, "StockMedia"))
        {
            throw new InvalidOperationException(
                $"Provedor de imagem desconhecido: {options.Image.Provider}.");
        }
    }

    public static void ValidateStockMedia(
        StockMediaOptions stockMedia,
        PexelsOptions pexels,
        PixabayOptions pixabay)
    {
        if (!stockMedia.Enabled ||
            stockMedia.Mode.Equals("Fake", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!stockMedia.Mode.Equals("Real", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "StockMedia:Mode deve ser Fake ou Real.");
        }

        var enabledProviders = stockMedia.Providers
            .Where(provider => provider.Enabled)
            .Select(provider => provider.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (pexels.Enabled && enabledProviders.Contains("Pexels"))
        {
            Require(pexels.ApiKey, "A chave do Pexels não foi configurada.");
            Require(pexels.BaseUrl, "A URL base do Pexels não foi configurada.");
        }

        if (pixabay.Enabled && enabledProviders.Contains("Pixabay"))
        {
            Require(pixabay.ApiKey, "A chave do Pixabay não foi configurada.");
            Require(pixabay.BaseUrl, "A URL base do Pixabay não foi configurada.");
        }
    }

    public static void ValidateSceneGeneration(SceneGenerationOptions options)
    {
        if (options.DesiredProjectDurationSeconds <= 0)
        {
            throw new InvalidOperationException(
                "SceneGeneration:DesiredProjectDurationSeconds deve ser maior que zero.");
        }

        if (options.TargetSceneCount <= 0)
        {
            throw new InvalidOperationException(
                "SceneGeneration:TargetSceneCount deve ser maior que zero.");
        }

        if (options.MinSceneDurationSeconds <= 0)
        {
            throw new InvalidOperationException(
                "SceneGeneration:MinSceneDurationSeconds deve ser maior que zero.");
        }

        if (options.MaxSceneDurationSeconds < options.MinSceneDurationSeconds)
        {
            throw new InvalidOperationException(
                "SceneGeneration:MaxSceneDurationSeconds deve ser maior ou igual ao mínimo.");
        }

        var minimumTotal =
            (long)options.TargetSceneCount * options.MinSceneDurationSeconds;
        var maximumTotal =
            (long)options.TargetSceneCount * options.MaxSceneDurationSeconds;
        if (options.DesiredProjectDurationSeconds < minimumTotal ||
            options.DesiredProjectDurationSeconds > maximumTotal)
        {
            throw new InvalidOperationException(
                "SceneGeneration:DesiredProjectDurationSeconds deve ficar entre " +
                $"{minimumTotal} e {maximumTotal} segundos para " +
                $"{options.TargetSceneCount} cenas.");
        }
    }

    public static void ValidateThumbnail(
        ThumbnailOptions options,
        AiProviderOptions aiOptions)
    {
        if (!options.Enabled)
        {
            return;
        }

        if (options.Width <= 0 ||
            options.Height <= 0 ||
            options.Width % 16 != 0 ||
            options.Height % 16 != 0)
        {
            throw new InvalidOperationException(
                "Thumbnail:Width e Thumbnail:Height devem ser positivos e múltiplos de 16.");
        }

        var pixels = (long)options.Width * options.Height;
        var ratio = Math.Max(options.Width, options.Height) /
                    (double)Math.Min(options.Width, options.Height);
        if (pixels is < 655_360 or > 8_294_400 || ratio > 3)
        {
            throw new InvalidOperationException(
                "As dimensões configuradas para a thumbnail não são aceitas pela API de imagens.");
        }

        if (options.MaxLines is < 3 or > 4)
        {
            throw new InvalidOperationException(
                "Thumbnail:MaxLines deve ser 3 ou 4.");
        }

        if (options.MinFontSize <= 0 ||
            options.MaxFontSize < options.MinFontSize)
        {
            throw new InvalidOperationException(
                "Os tamanhos de fonte configurados para a thumbnail são inválidos.");
        }

        if (options.Background.Provider.Equals(
                "OpenAI",
                StringComparison.OrdinalIgnoreCase))
        {
            Require(
                options.Background.Model,
                "O modelo da OpenAI para thumbnails não foi configurado.");
            if (string.IsNullOrWhiteSpace(options.Background.ApiKey) &&
                string.IsNullOrWhiteSpace(aiOptions.Text.ApiKey))
            {
                throw new InvalidOperationException(
                    "A chave da OpenAI para gerar thumbnails não foi configurada.");
            }
        }
        else if (!options.Background.Provider.Equals(
                     "Fake",
                     StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Provedor de thumbnail desconhecido: {options.Background.Provider}.");
        }

        if (!new[] { "low", "medium", "high", "auto" }.Contains(
                options.Background.Quality,
                StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Thumbnail:Background:Quality deve ser low, medium, high ou auto.");
        }
    }

    private static bool Is(string? value, string expected) =>
        value?.Equals(expected, StringComparison.OrdinalIgnoreCase) == true;

    private static void Require(string? value, string errorMessage)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException(errorMessage);
        }
    }
}

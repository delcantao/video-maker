using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Costs;
using VideoMaker.Infrastructure.Providers.Images;
using Pgvector.EntityFrameworkCore;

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
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.UseVector()));
        services.Configure<AssetStorageOptions>(
            configuration.GetSection(AssetStorageOptions.SectionName));
        services.Configure<FfmpegOptions>(
            configuration.GetSection(FfmpegOptions.SectionName));
        services.Configure<WorkerOptions>(
            configuration.GetSection(WorkerOptions.SectionName));
        var storageOptions = configuration
            .GetSection(AssetStorageOptions.SectionName)
            .Get<AssetStorageOptions>() ?? new AssetStorageOptions();
        var dataProtectionPath = Path.GetFullPath(
            Path.Combine(storageOptions.RootPath, "..", "keys"));
        Directory.CreateDirectory(dataProtectionPath);
        services.AddDataProtection()
            .SetApplicationName("VideoMaker")
            .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath));
        var sceneGenerationOptions = configuration
            .GetSection(SceneGenerationOptions.SectionName)
            .Get<SceneGenerationOptions>() ?? new SceneGenerationOptions();
        ValidateSceneGeneration(sceneGenerationOptions);
        services.Configure<SceneGenerationOptions>(
            configuration.GetSection(SceneGenerationOptions.SectionName));
        var scriptGenerationOptions = configuration
            .GetSection(ScriptGenerationOptions.SectionName)
            .Get<ScriptGenerationOptions>() ?? new ScriptGenerationOptions();
        ValidateScriptGeneration(scriptGenerationOptions);
        services.Configure<ScriptGenerationOptions>(
            configuration.GetSection(ScriptGenerationOptions.SectionName));
        var longFormOptions = configuration
            .GetSection(LongFormGenerationOptions.SectionName)
            .Get<LongFormGenerationOptions>() ?? new LongFormGenerationOptions();
        ValidateLongFormGeneration(longFormOptions);
        services.Configure<LongFormGenerationOptions>(
            configuration.GetSection(LongFormGenerationOptions.SectionName));
        services.AddSingleton<LocalFileStorage>();
        services.AddSingleton<BackgroundMusicPlaylistSelector>();
        services.AddSingleton<IApiCostCalculator, OpenAiCostCalculator>();
        services.AddSingleton<IApiCostCalculator, ElevenLabsCostCalculator>();
        services.AddSingleton<IApiCostCalculator, GoogleTtsCostCalculator>();
        services.AddSingleton<IApiCostCalculator, ViduCostCalculator>();
        services.AddSingleton<IApiCostCalculator, GoogleVeoCostCalculator>();
        services.AddSingleton<ApiCostCalculatorResolver>();
        services.AddScoped<IVideoApiUsageTracker, VideoApiUsageTracker>();
        services.AddScoped<ICharacterService, CharacterService>();

        services.AddAiProviders(configuration);
        services.AddThumbnails(configuration);
        services.AddStockMedia(configuration);
        services.AddYouTube(configuration);
        services.AddShorts(configuration);
        services.AddScoped<AbandonedJobRecoveryService>();
        services.AddScoped<IVideoRenderer, FfmpegVideoRenderer>();
        services.AddScoped<IProjectPipeline, ProjectPipeline>();
        return services;
    }

    public static IServiceCollection AddYouTube(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(YouTubeOptions.SectionName)
            .Get<YouTubeOptions>() ?? new YouTubeOptions();
        ValidateYouTube(options);
        services.Configure<YouTubeOptions>(
            configuration.GetSection(YouTubeOptions.SectionName));
        services.AddHttpClient<YouTubeService>(client =>
        {
            client.Timeout = TimeSpan.FromHours(2);
        }).RemoveAllLoggers();
        services.AddScoped<IYouTubeService>(
            provider => provider.GetRequiredService<YouTubeService>());
        services.AddScoped<IYouTubeAccessTokenProvider>(
            provider => provider.GetRequiredService<YouTubeService>());
        return services;
    }

    public static IServiceCollection AddShorts(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(ShortsOptions.SectionName)
            .Get<ShortsOptions>() ?? new ShortsOptions();
        ValidateShorts(options);
        services.Configure<ShortsOptions>(
            configuration.GetSection(ShortsOptions.SectionName));
        var manualOptions = configuration
            .GetSection(ManualContentIdeasOptions.SectionName)
            .Get<ManualContentIdeasOptions>() ??
            new ManualContentIdeasOptions();
        services.Configure<ManualContentIdeasOptions>(
            configuration.GetSection(
                ManualContentIdeasOptions.SectionName));
        var editorialOptions = configuration
            .GetSection(EditorialQueueOptions.SectionName)
            .Get<EditorialQueueOptions>() ?? new EditorialQueueOptions();
        ValidateEditorialQueue(editorialOptions);
        services.Configure<EditorialQueueOptions>(
            configuration.GetSection(EditorialQueueOptions.SectionName));
        services.AddHttpClient<YouTubeCommentProvider>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(2);
        }).RemoveAllLoggers();
        services.AddScoped<ICommentProvider>(
            provider => provider.GetRequiredService<YouTubeCommentProvider>());
        services.AddHttpClient<OpenAiEmbeddingProvider>(client =>
        {
            client.BaseAddress = new Uri("https://api.openai.com/v1/");
            client.Timeout = TimeSpan.FromMinutes(2);
        }).RemoveAllLoggers();
        if (Is(options.Embedding.Provider, "Fake"))
        {
            services.AddScoped<IEmbeddingProvider, FakeEmbeddingProvider>();
        }
        else
        {
            services.AddScoped<IEmbeddingProvider>(
                provider =>
                    provider.GetRequiredService<OpenAiEmbeddingProvider>());
        }

        services.AddHttpClient<OpenAiContentIdeaNormalizationProvider>(
            client =>
            {
                client.BaseAddress = new Uri("https://api.openai.com/v1/");
                client.Timeout = TimeSpan.FromMinutes(2);
            })
            .RemoveAllLoggers();
        if (Is(manualOptions.Provider, "Fake"))
        {
            services.AddScoped<
                IContentIdeaNormalizationProvider,
                FakeContentIdeaNormalizationProvider>();
        }
        else
        {
            services.AddScoped<IContentIdeaNormalizationProvider>(
                provider => provider.GetRequiredService<
                    OpenAiContentIdeaNormalizationProvider>());
        }

        services.AddScoped<IShortsAutomationService, ShortsAutomationService>();
        services.AddScoped<
            IManualContentIdeaService,
            Shorts.ManualContentIdeaService>();
        return services;
    }

    public static IServiceCollection AddAiProviders(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var options = configuration
            .GetSection(AiProviderOptions.SectionName)
            .Get<AiProviderOptions>() ?? new AiProviderOptions();
        var longFormOptions = configuration
            .GetSection(LongFormGenerationOptions.SectionName)
            .Get<LongFormGenerationOptions>() ?? new LongFormGenerationOptions();
        var aiVideoOptions = configuration
            .GetSection(AiVideoGenerationOptions.SectionName)
            .Get<AiVideoGenerationOptions>() ?? new AiVideoGenerationOptions();
        ValidateActiveProviders(options);
        ValidateAiVideoGeneration(aiVideoOptions);
        services.Configure<AiProviderOptions>(
            configuration.GetSection(AiProviderOptions.SectionName));
        services.Configure<AiVideoGenerationOptions>(
            configuration.GetSection(AiVideoGenerationOptions.SectionName));
        services.AddSingleton(ProviderDiagnostics.From(
            options,
            aiVideoOptions));

        services.AddHttpClient<OpenAiTextGenerationService>(client =>
        {
            client.BaseAddress = new Uri("https://api.openai.com/v1/");
            client.Timeout = TimeSpan.FromMinutes(
                longFormOptions.RequestTimeoutMinutes);
        });
        services.AddHttpClient<ElevenLabsTextToSpeechService>(client =>
        {
            client.BaseAddress = new Uri("https://api.elevenlabs.io/v1/");
            client.Timeout = TimeSpan.FromMinutes(2);
        });
        services.AddHttpClient<GoogleTextToSpeechService>(client =>
        {
            client.BaseAddress = new Uri("https://texttospeech.googleapis.com/");
            client.Timeout = TimeSpan.FromMinutes(2);
        }).RemoveAllLoggers();
        services.AddSingleton<
            IGoogleCloudAccessTokenProvider,
            GoogleCloudAccessTokenProvider>();
        services.AddHttpClient<GoogleVeoVideoGenerationService>(client =>
            client.Timeout = TimeSpan.FromMinutes(2));
        services.AddHttpClient<ViduQ2VideoGenerationService>(client =>
        {
            client.BaseAddress = new Uri("https://api.vidu.com/ent/v2/");
            client.Timeout = TimeSpan.FromMinutes(5);
        }).RemoveAllLoggers();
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
        else if (Is(options.Speech.Provider, ApiProviders.GoogleTts))
        {
            services.AddScoped<ITextToSpeechService>(
                provider => provider.GetRequiredService<GoogleTextToSpeechService>());
        }
        else
        {
            services.AddScoped<ITextToSpeechService>(
                provider => provider.GetRequiredService<ElevenLabsTextToSpeechService>());
        }

        if (!aiVideoOptions.Enabled)
        {
            services.AddScoped<
                IVideoGenerationService,
                DisabledAiVideoGenerationService>();
        }
        else if (Is(aiVideoOptions.Provider, "Fake"))
        {
            services.AddScoped<IVideoGenerationService, FakeVideoGenerationService>();
        }
        else if (Is(aiVideoOptions.Provider, "ViduQ2"))
        {
            services.AddScoped<IVideoGenerationService>(
                provider => provider.GetRequiredService<ViduQ2VideoGenerationService>());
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
        var aiVideoOptions = configuration
            .GetSection(AiVideoGenerationOptions.SectionName)
            .Get<AiVideoGenerationOptions>() ?? new AiVideoGenerationOptions();
        ValidateStockMedia(stockOptions, pexelsOptions, pixabayOptions);
        ValidateStockMediaImageFallbackAnimation(
            stockOptions,
            aiVideoOptions);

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
        services.AddScoped<
            IStockMediaImageAnimator,
            ViduStockMediaImageAnimator>();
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
            if (options.Speech.Speed is < 0.7 or > 1.2)
            {
                throw new InvalidOperationException(
                    "AiProviders:Speech:Speed deve ficar entre 0.7 e 1.2.");
            }
        }
        else if (Is(options.Speech.Provider, ApiProviders.GoogleTts))
        {
            Require(
                options.Speech.VoiceId,
                "O VoiceId do Google TTS não foi configurado.");
            Require(
                options.Speech.LanguageCode,
                "O LanguageCode do Google TTS não foi configurado.");
            Require(
                options.Speech.Model,
                "O modelo do Google TTS não foi configurado.");
            if (!options.Speech.LanguageCode.Contains(
                    "-",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "AiProviders:Speech:LanguageCode deve ser um locale BCP-47, " +
                    "por exemplo pt-BR, ao usar GoogleTTS.");
            }

            if (options.Speech.Speed is < 0.25 or > 2)
            {
                throw new InvalidOperationException(
                    "AiProviders:Speech:Speed deve ficar entre 0.25 e 2.0 " +
                    "ao usar GoogleTTS.");
            }
        }
        else if (!Is(options.Speech.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de voz desconhecido: {options.Speech.Provider}.");
        }

        if (!Is(options.Image.Provider, "Fake") &&
            !Is(options.Image.Provider, "StockMedia"))
        {
            throw new InvalidOperationException(
                $"Provedor de imagem desconhecido: {options.Image.Provider}.");
        }
    }

    public static void ValidateAiVideoGeneration(
        AiVideoGenerationOptions options)
    {
        if (options.MaxVideosPerProject < 0)
        {
            throw new InvalidOperationException(
                "AiVideoGeneration:MaxVideosPerProject não pode ser negativo.");
        }

        if (!options.Enabled)
        {
            return;
        }

        if (Is(options.Provider, "GoogleVeo"))
        {
            Require(
                options.GoogleProjectId,
                "O GoogleProjectId do Google Veo não foi configurado.");
            Require(options.Location, "A região do Google Veo não foi configurada.");
            Require(options.Model, "O modelo do Google Veo não foi configurado.");
        }
        else if (Is(options.Provider, "ViduQ2"))
        {
            Require(
                options.ApiKey,
                "A chave da API do Vidu não foi configurada.");
            Require(
                options.Model,
                "O modelo text-to-video do Vidu Q2 não foi configurado.");
            Require(
                options.ImageToVideoModel,
                "O modelo image-to-video do Vidu Q2 não foi configurado.");
            if (options.PollIntervalSeconds <= 0 ||
                options.TimeoutMinutes <= 0 ||
                options.MaxDownloadBytes <= 0)
            {
                throw new InvalidOperationException(
                    "Os limites de polling, timeout ou download do Vidu Q2 são inválidos.");
            }
        }
        else if (!Is(options.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de vídeo IA desconhecido: {options.Provider}.");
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

    public static void ValidateStockMediaImageFallbackAnimation(
        StockMediaOptions stockMedia,
        AiVideoGenerationOptions aiVideo)
    {
        var animation = stockMedia.ImageFallbackAnimation;
        if (!stockMedia.Enabled || !animation.Enabled)
        {
            return;
        }

        if (!Is(animation.Provider, "ViduQ2"))
        {
            throw new InvalidOperationException(
                "StockMedia:ImageFallbackAnimation:Provider deve ser ViduQ2.");
        }

        if (!aiVideo.Enabled ||
            !Is(aiVideo.Provider, "ViduQ2") ||
            string.IsNullOrWhiteSpace(aiVideo.ApiKey))
        {
            return;
        }

        Require(
            aiVideo.ImageToVideoModel,
            "O modelo image-to-video do Vidu Q2 não foi configurado.");
        if (aiVideo.PollIntervalSeconds <= 0 ||
            aiVideo.TimeoutMinutes <= 0 ||
            aiVideo.MaxDownloadBytes <= 0)
        {
            throw new InvalidOperationException(
                "Os limites de polling, timeout ou download do Vidu Q2 são inválidos.");
        }
    }

    public static void ValidateScriptGeneration(
        ScriptGenerationOptions options)
    {
        if (options.WordsPerMinute is < 80 or > 220)
        {
            throw new InvalidOperationException(
                "ScriptGeneration:WordsPerMinute deve ficar entre 80 e 220.");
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

    public static void ValidateLongFormGeneration(
        LongFormGenerationOptions options)
    {
        if (options.RequestTimeoutMinutes is < 2 or > 60)
        {
            throw new InvalidOperationException(
                "LongFormGeneration:RequestTimeoutMinutes deve ficar entre 2 e 60.");
        }

        if (!options.Enabled)
        {
            return;
        }

        Require(
            options.TextModel,
            "LongFormGeneration:TextModel não foi configurado.");
        if (options.EstimatedWordsPerMinute is < 80 or > 220)
        {
            throw new InvalidOperationException(
                "LongFormGeneration:EstimatedWordsPerMinute deve ficar entre 80 e 220.");
        }

        if (options.MinSceneDurationSeconds <= 0 ||
            options.PreferredSceneDurationSeconds <
            options.MinSceneDurationSeconds ||
            options.MaxSceneDurationSeconds <
            options.PreferredSceneDurationSeconds)
        {
            throw new InvalidOperationException(
                "LongFormGeneration exige MinSceneDurationSeconds <= " +
                "PreferredSceneDurationSeconds <= MaxSceneDurationSeconds.");
        }

        if (options.StockMediaTargetPercent is < 50 or > 100)
        {
            throw new InvalidOperationException(
                "LongFormGeneration:StockMediaTargetPercent deve ficar entre 50 e 100.");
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
            options.InstagramWidth <= 0 ||
            options.InstagramHeight <= 0)
        {
            throw new InvalidOperationException(
                "As dimensões finais das thumbnails devem ser positivas.");
        }

        ValidateImageDimensions(
            options.Width,
            options.Height,
            "Thumbnail:Width e Thumbnail:Height");
        ValidateImageDimensions(
            options.InstagramGenerationWidth,
            options.InstagramGenerationHeight,
            "Thumbnail:InstagramGenerationWidth e Thumbnail:InstagramGenerationHeight");

        if (options.SafeMarginHorizontal * 2 >= options.Width ||
            options.SafeMarginVertical * 2 >= options.Height ||
            options.InstagramSafeMarginHorizontal * 2 >=
                options.InstagramWidth ||
            options.InstagramSafeMarginVertical * 2 >=
                options.InstagramHeight)
        {
            throw new InvalidOperationException(
                "As margens seguras das thumbnails são maiores que a área disponível.");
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

    public static void ValidateYouTube(YouTubeOptions options)
    {
        if (!options.Enabled)
        {
            return;
        }

        var hasAnyCredential =
            !string.IsNullOrWhiteSpace(options.ClientId) ||
            !string.IsNullOrWhiteSpace(options.ClientSecret);
        if (hasAnyCredential)
        {
            Require(
                options.ClientId,
                "YouTube:ClientId não foi configurado.");
            Require(
                options.ClientSecret,
                "YouTube:ClientSecret não foi configurado.");
            if (!Uri.TryCreate(
                    options.RedirectUri,
                    UriKind.Absolute,
                    out var redirectUri) ||
                redirectUri.Scheme is not ("http" or "https"))
            {
                throw new InvalidOperationException(
                    "YouTube:RedirectUri deve ser uma URL HTTP ou HTTPS absoluta.");
            }
        }

        if (!new[] { "private", "unlisted", "public" }.Contains(
                options.PrivacyStatus,
                StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "YouTube:PrivacyStatus deve ser private, unlisted ou public.");
        }
    }

    public static void ValidateShorts(ShortsOptions options)
    {
        if (options.MaxVideosPerDay <= 0)
        {
            throw new InvalidOperationException(
                "Shorts:MaxVideosPerDay deve ser maior que zero.");
        }

        if (options.SimilarityThreshold is <= 0 or > 1)
        {
            throw new InvalidOperationException(
                "Shorts:SimilarityThreshold deve estar entre zero e um.");
        }

        if (!string.IsNullOrWhiteSpace(options.RequiredHashtag) &&
            (!options.RequiredHashtag.Trim().StartsWith('#') ||
             options.RequiredHashtag.Any(char.IsWhiteSpace) ||
             options.RequiredHashtag.Trim().Length > 64))
        {
            throw new InvalidOperationException(
                "Shorts:RequiredHashtag deve começar com #, não pode " +
                "conter espaços e deve ter no máximo 64 caracteres.");
        }

        if (options.TargetSceneCount <= 0 ||
            options.MinSceneDurationSeconds <= 0 ||
            options.MaxSceneDurationSeconds <
            options.MinSceneDurationSeconds)
        {
            throw new InvalidOperationException(
                "A configuração de cenas dos Shorts é inválida.");
        }

        var minimumDuration =
            options.TargetSceneCount * options.MinSceneDurationSeconds;
        var maximumDuration =
            options.TargetSceneCount * options.MaxSceneDurationSeconds;
        if (options.DesiredDurationSeconds < minimumDuration ||
            options.DesiredDurationSeconds > maximumDuration)
        {
            throw new InvalidOperationException(
                "Shorts:DesiredDurationSeconds não cabe na quantidade e " +
                "duração configuradas para as cenas.");
        }

        if (options.Width <= 0 || options.Height <= 0 ||
            options.Embedding.Dimensions is <= 0 or > 2_000)
        {
            throw new InvalidOperationException(
                "As dimensões do Short ou do embedding são inválidas.");
        }

        if (!Is(options.Embedding.Provider, "OpenAI") &&
            !Is(options.Embedding.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de embedding desconhecido: " +
                $"{options.Embedding.Provider}.");
        }
    }

    public static void ValidateEditorialQueue(
        EditorialQueueOptions options)
    {
        if (options.MaxPublicationsPerDay <= 0)
        {
            throw new InvalidOperationException(
                "EditorialQueue:MaxPublicationsPerDay deve ser maior que zero.");
        }

        if (options.MaxQuestionsPerBatch is <= 0 or > 500)
        {
            throw new InvalidOperationException(
                "EditorialQueue:MaxQuestionsPerBatch deve ficar entre 1 e 500.");
        }

        if (options.PollIntervalMinutes <= 0 ||
            options.PipelinePollIntervalSeconds < 2)
        {
            throw new InvalidOperationException(
                "Os intervalos da fila editorial são inválidos.");
        }

        if (!Enum.IsDefined(options.DefaultKind))
        {
            throw new InvalidOperationException(
                "EditorialQueue:DefaultKind é inválido.");
        }
    }

    private static void ValidateImageDimensions(
        int width,
        int height,
        string optionNames)
    {
        if (width <= 0 ||
            height <= 0 ||
            width % 16 != 0 ||
            height % 16 != 0)
        {
            throw new InvalidOperationException(
                $"{optionNames} devem ser positivos e múltiplos de 16.");
        }

        var pixels = (long)width * height;
        var ratio = Math.Max(width, height) /
                    (double)Math.Min(width, height);
        if (pixels is < 655_360 or > 8_294_400 || ratio > 3)
        {
            throw new InvalidOperationException(
                $"{optionNames} não são aceitos pela API de imagens.");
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

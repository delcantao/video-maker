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
        services.AddSingleton<LocalFileStorage>();

        services.AddAiProviders(configuration);
        services.AddStockMedia(configuration);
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
        else
        {
            services.AddScoped<IVideoGenerationService>(
                provider => provider.GetRequiredService<GoogleVeoVideoGenerationService>());
        }

        services.AddScoped<IImageGenerationService, FakeImageGenerationService>();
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
        else if (!Is(options.Video.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                $"Provedor de vídeo desconhecido: {options.Video.Provider}.");
        }

        if (!Is(options.Image.Provider, "Fake"))
        {
            throw new InvalidOperationException(
                "Somente o provedor Fake de imagens está disponível nesta etapa.");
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

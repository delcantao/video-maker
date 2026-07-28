using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class ThumbnailGenerationTests
{
    [Fact]
    public async Task ComposerCreatesExactThumbnailDimensions()
    {
        var outputPath = Path.Combine(
            Path.GetTempPath(),
            $"thumbnail-{Guid.NewGuid():N}.png");
        try
        {
            var options = CreateOptions();
            var composer = new ThumbnailComposer(options);

            await composer.ComposeAsync(
                await CreateBackgroundAsync(),
                "Por que o céu muda de cor?",
                ["céu", "cor"],
                outputPath,
                CancellationToken.None);

            using var thumbnail = await Image.LoadAsync<Rgba32>(outputPath);
            Assert.Equal(1280, thumbnail.Width);
            Assert.Equal(720, thumbnail.Height);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    [Fact]
    public async Task GenerationServiceStoresBackgroundAndComposedThumbnail()
    {
        var rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-thumbnail-tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new LocalFileStorage(Options.Create(
                new AssetStorageOptions { RootPath = rootPath }));
            var aiOptions = Options.Create(new AiProviderOptions());
            var thumbnailOptions = Options.Create(CreateOptions());
            var service = new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(aiOptions),
                new ThumbnailComposer(thumbnailOptions.Value),
                storage,
                thumbnailOptions);

            var result = await service.GenerateAsync(
                new ThumbnailGenerationRequest
                {
                    ProjectId = Guid.NewGuid(),
                    OriginalQuestion = "Por que o céu parece azul?",
                    VideoTitle = "A ciência do céu azul",
                    ScenePrompts = ["blue sky, sunlight and atmosphere"]
                },
                CancellationToken.None);

            Assert.True(File.Exists(storage.GetAbsolutePath(
                result.BackgroundFilePath)));
            Assert.True(File.Exists(storage.GetAbsolutePath(
                result.ThumbnailFilePath)));
            Assert.Equal("A ciência do céu azul", result.Question);
            Assert.Equal("Fake", result.Provider);
        }
        finally
        {
            if (Directory.Exists(rootPath))
            {
                Directory.Delete(rootPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task GenerationServiceCreatesExactInstagramDimensions()
    {
        var rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-instagram-thumbnail-tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new LocalFileStorage(Options.Create(
                new AssetStorageOptions { RootPath = rootPath }));
            var aiOptions = Options.Create(new AiProviderOptions());
            var thumbnailOptions = Options.Create(CreateOptions());
            var service = new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(aiOptions),
                new ThumbnailComposer(thumbnailOptions.Value),
                storage,
                thumbnailOptions);

            var result = await service.GenerateAsync(
                new ThumbnailGenerationRequest
                {
                    ProjectId = Guid.NewGuid(),
                    Format = ThumbnailFormat.Instagram,
                    OriginalQuestion = "Como as estrelas nascem?",
                    VideoTitle = "O nascimento das estrelas"
                },
                CancellationToken.None);

            using var thumbnail = await Image.LoadAsync<Rgba32>(
                storage.GetAbsolutePath(result.ThumbnailFilePath));
            Assert.Equal(1080, thumbnail.Width);
            Assert.Equal(1350, thumbnail.Height);
            Assert.EndsWith(
                "thumbnail-instagram.png",
                result.ThumbnailFilePath,
                StringComparison.Ordinal);
        }
        finally
        {
            if (Directory.Exists(rootPath))
            {
                Directory.Delete(rootPath, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OpenAiBackgroundProviderUsesImageGenerationEndpoint()
    {
        var imageBytes = await CreateBackgroundAsync();
        var handler = new CaptureHandler(imageBytes);
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.openai.com/v1/")
        };
        var options = Options.Create(CreateOptions());
        options.Value.Background.ApiKey = "test-only";
        var provider = new OpenAiThumbnailBackgroundGenerationService(
            client,
            options,
            Options.Create(new AiProviderOptions()),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));

        var result = await provider.GenerateAsync(
            new ThumbnailBackgroundGenerationRequest
            {
                Prompt = "educational thumbnail background, no text",
                Width = 1280,
                Height = 720
            },
            CancellationToken.None);

        Assert.Equal(
            "https://api.openai.com/v1/images/generations",
            handler.RequestUri?.ToString());
        using var requestJson = JsonDocument.Parse(
            Assert.IsType<string>(handler.RequestBody));
        Assert.Equal(
            "gpt-image-2",
            requestJson.RootElement.GetProperty("model").GetString());
        Assert.Equal(
            "1280x720",
            requestJson.RootElement.GetProperty("size").GetString());
        Assert.Equal(
            "medium",
            requestJson.RootElement.GetProperty("quality").GetString());
        Assert.Equal("request-test", result.ExternalRequestId);
        Assert.Equal(imageBytes, result.ImageBytes);
    }

    private static ThumbnailOptions CreateOptions() => new()
    {
        FontPath = Path.Combine(
            AppContext.BaseDirectory,
            "fonts",
            "bebas-neue",
            "BebasNeue-Regular.ttf"),
        Background = new ThumbnailBackgroundOptions
        {
            Provider = "Fake",
            Model = "gpt-image-2",
            Quality = "medium"
        }
    };

    private static async Task<byte[]> CreateBackgroundAsync()
    {
        using var image = new Image<Rgba32>(
            1280,
            720,
            new Rgba32(24, 64, 110));
        await using var output = new MemoryStream();
        await image.SaveAsPngAsync(output);
        return output.ToArray();
    }

    private sealed class CaptureHandler(byte[] imageBytes) : HttpMessageHandler
    {
        public Uri? RequestUri { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUri = request.RequestUri;
            RequestBody = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    data = new[]
                    {
                        new
                        {
                            b64_json = Convert.ToBase64String(imageBytes)
                        }
                    }
                })
            };
            response.Headers.Add("x-request-id", "request-test");
            return response;
        }
    }

}

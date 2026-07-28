using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class StockMediaImageAnimatorTests
{
    [Fact]
    public async Task AnimatesStockImageWithViduAndPreservesSource()
    {
        var handler = new ViduHandler();
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var aiOptions = ViduOptions("test-key");
            var animator = CreateAnimator(
                handler,
                storage,
                aiOptions);
            var source = await CreateSourceAsync(storage);

            var result = await animator.TryAnimateAsync(
                source,
                Request(source, 6),
                CancellationToken.None);

            Assert.NotNull(result);
            Assert.Equal("ViduQ2", result.Provider);
            Assert.Equal("viduq2-turbo", result.Model);
            Assert.Equal(source, result.SourceAsset);
            Assert.Contains(
                handler.Paths,
                path => path.EndsWith("/img2video", StringComparison.Ordinal));
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    [Fact]
    public async Task KeepsStaticImageWhenViduKeyIsMissing()
    {
        var handler = new ViduHandler();
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var animator = CreateAnimator(
                handler,
                storage,
                ViduOptions(""));
            var source = await CreateSourceAsync(storage);

            var result = await animator.TryAnimateAsync(
                source,
                Request(source, 6),
                CancellationToken.None);

            Assert.Null(result);
            Assert.Empty(handler.Paths);
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    [Fact]
    public async Task KeepsStaticImageWhenNarrationExceedsViduLimit()
    {
        var handler = new ViduHandler();
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var animator = CreateAnimator(
                handler,
                storage,
                ViduOptions("test-key"));
            var source = await CreateSourceAsync(storage);
            var request = Request(source, 11);
            request.TargetDurationSeconds = 10.1;

            var result = await animator.TryAnimateAsync(
                source,
                request,
                CancellationToken.None);

            Assert.Null(result);
            Assert.Empty(handler.Paths);
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    [Fact]
    public async Task KeepsStaticImageWhenViduFails()
    {
        var handler = new ViduHandler(failStart: true);
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var animator = CreateAnimator(
                handler,
                storage,
                ViduOptions("test-key"));
            var source = await CreateSourceAsync(storage);

            var result = await animator.TryAnimateAsync(
                source,
                Request(source, 6),
                CancellationToken.None);

            Assert.Null(result);
            Assert.Single(handler.Paths);
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    private static ViduStockMediaImageAnimator CreateAnimator(
        HttpMessageHandler handler,
        LocalFileStorage storage,
        IOptions<AiProviderOptions> aiOptions)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.vidu.test/ent/v2/")
        };
        var vidu = new ViduQ2VideoGenerationService(
            client,
            storage,
            aiOptions,
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));
        return new ViduStockMediaImageAnimator(
            vidu,
            Options.Create(new StockMediaOptions
            {
                ImageFallbackAnimation = new()
                {
                    Enabled = true,
                    Provider = "ViduQ2"
                }
            }),
            aiOptions,
            NullLogger<ViduStockMediaImageAnimator>.Instance);
    }

    private static IOptions<AiProviderOptions> ViduOptions(string apiKey) =>
        Options.Create(new AiProviderOptions
        {
            Video = new VideoProviderOptions
            {
                Provider = "StockMedia",
                Model = "viduq2",
                ImageToVideoModel = "viduq2-turbo",
                ApiKey = apiKey,
                Resolution = "720p",
                PollIntervalSeconds = 0,
                TimeoutMinutes = 1,
                MaxDownloadBytes = 1024 * 1024
            }
        });

    private static async Task<StockMediaAsset> CreateSourceAsync(
        LocalFileStorage storage)
    {
        var projectId = Guid.NewGuid();
        var sceneId = Guid.NewGuid();
        var path = storage.GetSceneFile(
            projectId,
            sceneId,
            "stock-pexels-source.jpg");
        await File.WriteAllBytesAsync(
            storage.PrepareFile(path),
            [1, 2, 3, 4]);
        return new StockMediaAsset
        {
            Provider = "Pexels",
            ProviderAssetId = "source-123",
            MediaType = StockMediaType.Image,
            SourceUrl = "https://www.pexels.com/photo/source-123",
            DownloadUrl = "https://images.pexels.com/source-123.jpg",
            LocalPath = path,
            SearchQuery = "educational subject"
        };
    }

    private static VideoGenerationRequest Request(
        StockMediaAsset source,
        int duration) =>
        new()
        {
            ProjectId = Guid.NewGuid(),
            SceneId = Guid.NewGuid(),
            Prompt = "Subtle cinematic movement.",
            DurationSeconds = duration,
            TargetDurationSeconds = duration,
            AspectRatio = "16:9",
            Resolution = "720p",
            FirstFrameImagePath = source.LocalPath,
            Model = "viduq2-turbo"
        };

    private static LocalFileStorage CreateStorage(string rootPath) =>
        new(Options.Create(
            new AssetStorageOptions { RootPath = rootPath }));

    private static string CreateRootPath() => Path.Combine(
        Path.GetTempPath(),
        "videomaker-stock-animation-tests",
        Guid.NewGuid().ToString("N"));

    private static void DeleteRootPath(string rootPath)
    {
        if (Directory.Exists(rootPath))
        {
            Directory.Delete(rootPath, recursive: true);
        }
    }

    private sealed class ViduHandler(bool failStart = false)
        : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Paths.Add(path);
            if (request.Method == HttpMethod.Post)
            {
                return Task.FromResult(
                    failStart
                        ? new HttpResponseMessage(
                            HttpStatusCode.ServiceUnavailable)
                        : Json(new
                        {
                            task_id = "vidu-animation-task",
                            state = "created"
                        }));
            }

            if (path.EndsWith(
                    "/tasks/vidu-animation-task/creations",
                    StringComparison.Ordinal))
            {
                return Task.FromResult(Json(new
                {
                    state = "success",
                    creations = new[]
                    {
                        new
                        {
                            id = "creation-123",
                            url = "https://cdn.vidu.test/animation.mp4"
                        }
                    }
                }));
            }

            if (request.RequestUri.Host.Equals(
                    "cdn.vidu.test",
                    StringComparison.OrdinalIgnoreCase))
            {
                var content = new ByteArrayContent(
                    [0, 0, 0, 24, 102, 116, 121, 112]);
                content.Headers.ContentType =
                    new MediaTypeHeaderValue("video/mp4");
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = content
                });
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(object value) => new(
            HttpStatusCode.OK)
        {
            Content = JsonContent.Create(value)
        };
    }
}

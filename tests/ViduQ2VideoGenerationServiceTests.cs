using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class ViduQ2VideoGenerationServiceTests
{
    [Fact]
    public async Task GeneratesTextToVideoPollsAndStoresMp4()
    {
        var videoBytes = new byte[]
        {
            0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p',
            (byte)'i', (byte)'s', (byte)'o', (byte)'m'
        };
        var handler = new ViduHandler(videoBytes);
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var service = CreateService(handler, storage);
            var request = new VideoGenerationRequest
            {
                ProjectId = Guid.NewGuid(),
                SceneId = Guid.NewGuid(),
                Prompt = "A spacecraft crossing a blue nebula.",
                DurationSeconds = 8,
                AspectRatio = "16:9",
                Resolution = "720p"
            };

            var result = await service.GenerateAsync(
                request,
                CancellationToken.None);

            Assert.Equal("ViduQ2", result.Provider);
            Assert.Equal("viduq2", result.Model);
            Assert.Equal("vidu-task-123", result.ExternalJobId);
            Assert.Equal(8, result.DurationSeconds);
            Assert.Equal(
                videoBytes,
                await File.ReadAllBytesAsync(
                    storage.GetAbsolutePath(result.VideoFilePath)));
            Assert.Equal(2, handler.PollCount);
            Assert.All(
                handler.ApiAuthorizations,
                value => Assert.Equal("Token test-key", value));

            var start = Assert.Single(
                handler.Requests,
                item => item.Path.EndsWith(
                    "/text2video",
                    StringComparison.Ordinal));
            using var body = JsonDocument.Parse(start.Body!);
            Assert.Equal(
                "viduq2",
                body.RootElement.GetProperty("model").GetString());
            Assert.Equal(
                "16:9",
                body.RootElement.GetProperty("aspect_ratio").GetString());
            Assert.Equal(
                "720p",
                body.RootElement.GetProperty("resolution").GetString());
            Assert.False(body.RootElement.GetProperty("bgm").GetBoolean());
            Assert.False(
                body.RootElement.GetProperty("off_peak").GetBoolean());
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    [Fact]
    public async Task UsesImageToVideoWhenFirstFrameIsProvided()
    {
        var handler = new ViduHandler([1, 2, 3, 4]);
        var rootPath = CreateRootPath();
        try
        {
            var storage = CreateStorage(rootPath);
            var projectId = Guid.NewGuid();
            var sceneId = Guid.NewGuid();
            var firstFramePath = storage.GetSceneFile(
                projectId,
                sceneId,
                "first-frame.webp");
            await File.WriteAllBytesAsync(
                storage.PrepareFile(firstFramePath),
                [10, 20, 30, 40]);
            var service = CreateService(handler, storage);

            var result = await service.GenerateAsync(
                new VideoGenerationRequest
                {
                    ProjectId = projectId,
                    SceneId = sceneId,
                    Prompt = "The subject turns toward the camera.",
                    DurationSeconds = 12,
                    Resolution = "1080p",
                    FirstFrameImagePath = firstFramePath
                },
                CancellationToken.None);

            Assert.Equal("viduq2-turbo", result.Model);
            Assert.Equal(10, result.DurationSeconds);
            var start = Assert.Single(
                handler.Requests,
                item => item.Path.EndsWith(
                    "/img2video",
                    StringComparison.Ordinal));
            using var body = JsonDocument.Parse(start.Body!);
            Assert.Equal(
                "viduq2-turbo",
                body.RootElement.GetProperty("model").GetString());
            Assert.Contains(
                "subject turns toward the camera",
                body.RootElement.GetProperty("prompt").GetString(),
                StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith(
                "data:image/webp;base64,",
                body.RootElement
                    .GetProperty("images")[0]
                    .GetString(),
                StringComparison.Ordinal);
            Assert.False(body.RootElement.GetProperty("audio").GetBoolean());
        }
        finally
        {
            DeleteRootPath(rootPath);
        }
    }

    private static ViduQ2VideoGenerationService CreateService(
        HttpMessageHandler handler,
        LocalFileStorage storage)
    {
        var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.vidu.test/ent/v2/")
        };
        return new ViduQ2VideoGenerationService(
            client,
            storage,
            Options.Create(new AiVideoGenerationOptions
            {
                Enabled = true,
                Provider = "ViduQ2",
                Model = "viduq2",
                ImageToVideoModel = "viduq2-turbo",
                ApiKey = "test-key",
                Resolution = "720p",
                PollIntervalSeconds = 0,
                TimeoutMinutes = 1,
                MaxDownloadBytes = 1024 * 1024
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));
    }

    private static LocalFileStorage CreateStorage(string rootPath) =>
        new(Options.Create(
            new AssetStorageOptions { RootPath = rootPath }));

    private static string CreateRootPath() => Path.Combine(
        Path.GetTempPath(),
        "videomaker-vidu-tests",
        Guid.NewGuid().ToString("N"));

    private static void DeleteRootPath(string rootPath)
    {
        if (Directory.Exists(rootPath))
        {
            Directory.Delete(rootPath, recursive: true);
        }
    }

    private sealed class ViduHandler(byte[] videoBytes) : HttpMessageHandler
    {
        public List<CapturedRequest> Requests { get; } = [];
        public List<string?> ApiAuthorizations { get; } = [];
        public int PollCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            var body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new CapturedRequest(path, body));
            if (request.RequestUri.Host.Equals(
                    "api.vidu.test",
                    StringComparison.OrdinalIgnoreCase))
            {
                ApiAuthorizations.Add(
                    request.Headers.Authorization?.ToString());
            }

            if (request.Method == HttpMethod.Post)
            {
                return Json(new
                {
                    task_id = "vidu-task-123",
                    state = "created"
                });
            }

            if (path.Contains(
                    "/tasks/vidu-task-123/creations",
                    StringComparison.Ordinal))
            {
                PollCount++;
                return PollCount == 1
                    ? Json(new { state = "processing" })
                    : Json(new
                    {
                        state = "success",
                        err_code = "",
                        creations = new[]
                        {
                            new
                            {
                                id = "creation-456",
                                url = "https://cdn.vidu.test/video.mp4"
                            }
                        }
                    });
            }

            if (request.RequestUri.Host.Equals(
                    "cdn.vidu.test",
                    StringComparison.OrdinalIgnoreCase))
            {
                var content = new ByteArrayContent(videoBytes);
                content.Headers.ContentType =
                    new MediaTypeHeaderValue("video/mp4");
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = content
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json(object value) => new(
            HttpStatusCode.OK)
        {
            Content = JsonContent.Create(value)
        };
    }

    private sealed record CapturedRequest(string Path, string? Body);
}

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class YouTubeServiceTests
{
    [Fact]
    public async Task OAuthAndPublishUseResumableUploadAndCustomThumbnail()
    {
        var rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-youtube-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootPath);
        try
        {
            var storage = new LocalFileStorage(Options.Create(
                new AssetStorageOptions
                {
                    RootPath = Path.Combine(rootPath, "assets")
                }));
            var databaseOptions =
                new DbContextOptionsBuilder<VideoMakerDbContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                    .Options;
            await using var db = new VideoMakerDbContext(databaseOptions);
            var project = new VideoProject
            {
                Title = "Teste do YouTube",
                OriginalQuestion = "Como funciona?"
            };
            db.Projects.Add(project);
            await db.SaveChangesAsync();

            var videoPath = storage.GetProjectFile(
                project.Id,
                "output",
                "final.mp4");
            await File.WriteAllBytesAsync(
                storage.PrepareFile(videoPath),
                [0, 0, 0, 24, 102, 116, 121, 112, 105, 115, 111, 109]);
            var thumbnailPath = storage.GetProjectFile(
                project.Id,
                "thumbnail",
                "thumbnail.png");
            using (var image = new Image<Rgba32>(
                       1280,
                       720,
                       new Rgba32(30, 60, 100)))
            {
                await image.SaveAsPngAsync(storage.PrepareFile(thumbnailPath));
            }

            var handler = new YouTubeHandler();
            var service = new YouTubeService(
                new HttpClient(handler),
                db,
                storage,
                DataProtectionProvider.Create(
                    new DirectoryInfo(Path.Combine(rootPath, "keys"))),
                Options.Create(new YouTubeOptions
                {
                    ClientId = "client-id",
                    ClientSecret = "client-secret",
                    RedirectUri =
                        "http://localhost:8080/youtube/oauth/callback"
                }),
                NullLogger<YouTubeService>.Instance);

            await service.CompleteAuthorizationAsync(
                "authorization-code",
                CancellationToken.None);
            var result = await service.PublishAsync(
                new YouTubePublishRequest
                {
                    ProjectId = project.Id,
                    Title = project.Title,
                    Description = "Descrição educativa.",
                    VideoFilePath = videoPath,
                    ThumbnailFilePath = thumbnailPath
                },
                CancellationToken.None);

            Assert.True(await service.IsConnectedAsync(CancellationToken.None));
            Assert.Equal("video-test-123", result.VideoId);
            Assert.Equal(
                "https://youtu.be/video-test-123",
                result.VideoUrl);
            Assert.True(result.ThumbnailUploaded);
            Assert.True(handler.StartedResumableUpload);
            Assert.True(handler.UploadedVideo);
            Assert.True(handler.UploadedThumbnail);
            Assert.Equal("Bearer", handler.Authorization?.Scheme);

            db.ChangeTracker.Clear();
            var storedProject = await db.Projects.SingleAsync(
                item => item.Id == project.Id);
            Assert.Equal("video-test-123", storedProject.YouTubeVideoId);
            Assert.True(storedProject.YouTubeThumbnailUploaded);
            var credential = await db.YouTubeCredentials.SingleAsync();
            Assert.DoesNotContain(
                "access-token",
                credential.ProtectedAccessToken,
                StringComparison.Ordinal);
            Assert.DoesNotContain(
                "refresh-token",
                credential.ProtectedRefreshToken!,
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

    private sealed class YouTubeHandler : HttpMessageHandler
    {
        public bool StartedResumableUpload { get; private set; }
        public bool UploadedVideo { get; private set; }
        public bool UploadedThumbnail { get; private set; }
        public AuthenticationHeaderValue? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var uri = request.RequestUri?.ToString() ?? "";
            if (uri.Equals(
                    "https://oauth2.googleapis.com/token",
                    StringComparison.Ordinal))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new
                    {
                        access_token = "access-token",
                        expires_in = 3600,
                        refresh_token = "refresh-token",
                        scope = YouTubeService.UploadScope,
                        token_type = "Bearer"
                    })
                });
            }

            Authorization = request.Headers.Authorization;
            if (request.Method == HttpMethod.Post &&
                uri.Contains("/videos?", StringComparison.Ordinal))
            {
                StartedResumableUpload = true;
                var response = new HttpResponseMessage(HttpStatusCode.OK);
                response.Headers.Location =
                    new Uri("https://upload.example.test/session");
                return Task.FromResult(response);
            }

            if (request.Method == HttpMethod.Put &&
                uri.Equals(
                    "https://upload.example.test/session",
                    StringComparison.Ordinal))
            {
                UploadedVideo = true;
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.Created)
                    {
                        Content = JsonContent.Create(new
                        {
                            id = "video-test-123"
                        })
                    });
            }

            if (request.Method == HttpMethod.Post &&
                uri.Contains("/thumbnails/set?", StringComparison.Ordinal))
            {
                UploadedThumbnail = true;
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new
                        {
                            items = Array.Empty<object>()
                        })
                    });
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}

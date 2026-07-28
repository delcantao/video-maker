using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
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
    public async Task UploadPermissionDoesNotDependOnCommentsPermission()
    {
        var rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-youtube-scope-tests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(rootPath);
        try
        {
            var databaseOptions =
                new DbContextOptionsBuilder<VideoMakerDbContext>()
                    .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
                    .Options;
            await using var db = new VideoMakerDbContext(databaseOptions);
            db.YouTubeCredentials.Add(new YouTubeCredential
            {
                ProtectedAccessToken = "not-used",
                ProtectedRefreshToken = "not-used",
                Scope = YouTubeService.UploadScope,
                AccessTokenExpiresAt = DateTimeOffset.UtcNow.AddHours(1)
            });
            await db.SaveChangesAsync();
            var service = new YouTubeService(
                new HttpClient(new YouTubeHandler()),
                db,
                new LocalFileStorage(Options.Create(
                    new AssetStorageOptions
                    {
                        RootPath = Path.Combine(rootPath, "assets")
                    })),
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

            Assert.True(await service.HasUploadPermissionAsync(default));
            Assert.False(await service.HasCommentsPermissionAsync(default));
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
            var account = await service.GetConnectedAccountAsync(
                CancellationToken.None);
            Assert.NotNull(account);
            Assert.True(account.IsIdentified);
            Assert.False(account.RequiresReconnect);
            Assert.Equal("UC-test-channel", account.ChannelId);
            Assert.Equal("Canal Educativo", account.ChannelTitle);
            Assert.Equal("video-test-123", result.VideoId);
            Assert.Equal(
                "https://youtu.be/video-test-123",
                result.VideoUrl);
            Assert.True(result.ThumbnailUploaded);
            Assert.True(handler.StartedResumableUpload);
            Assert.True(handler.UploadedVideo);
            Assert.True(handler.UploadedThumbnail);
            Assert.True(handler.ReadChannel);
            Assert.Equal("Bearer", handler.Authorization?.Scheme);
            using var uploadMetadata = JsonDocument.Parse(
                handler.UploadMetadataJson!);
            var status = uploadMetadata.RootElement.GetProperty("status");
            Assert.Equal(
                "public",
                status.GetProperty("privacyStatus").GetString());
            Assert.True(
                status.GetProperty("containsSyntheticMedia").GetBoolean());
            Assert.Equal(
                "Descrição educativa.",
                uploadMetadata.RootElement
                    .GetProperty("snippet")
                    .GetProperty("description")
                    .GetString());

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
            Assert.Equal("UC-test-channel", credential.ChannelId);
            Assert.Equal("Canal Educativo", credential.ChannelTitle);
            Assert.Equal(
                "https://images.example.test/channel.jpg",
                credential.ChannelThumbnailUrl);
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
    public async Task ForbiddenThumbnailExplainsEligibilityAndCanRetryWithoutVideoUpload()
    {
        var rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-youtube-thumbnail-tests",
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
                Title = "Teste de retry da thumbnail",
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

            var handler = new YouTubeHandler
            {
                RejectThumbnail = true
            };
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
            var firstResult = await service.PublishAsync(
                new YouTubePublishRequest
                {
                    ProjectId = project.Id,
                    Title = project.Title,
                    Description = "Descrição educativa.",
                    VideoFilePath = videoPath,
                    ThumbnailFilePath = thumbnailPath
                },
                CancellationToken.None);

            Assert.False(firstResult.ThumbnailUploaded);
            Assert.Contains(
                "Qualificação para recursos",
                firstResult.Warning,
                StringComparison.Ordinal);
            Assert.Equal(1, handler.VideoUploadCount);
            Assert.Equal(1, handler.ThumbnailUploadCount);

            db.ChangeTracker.Clear();
            var storedProject = await db.Projects.SingleAsync(
                item => item.Id == project.Id);
            Assert.Equal("video-test-123", storedProject.YouTubeVideoId);
            Assert.False(storedProject.YouTubeThumbnailUploaded);
            Assert.Contains(
                "Reenviar thumbnail",
                storedProject.YouTubeUploadWarning,
                StringComparison.Ordinal);

            handler.RejectThumbnail = false;
            var retryResult = await service.PublishAsync(
                new YouTubePublishRequest
                {
                    ProjectId = project.Id,
                    Title = project.Title,
                    Description = "Descrição educativa.",
                    VideoFilePath = videoPath,
                    ThumbnailFilePath = thumbnailPath,
                    ExistingVideoId = firstResult.VideoId
                },
                CancellationToken.None);

            Assert.True(retryResult.ThumbnailUploaded);
            Assert.Equal(1, handler.VideoUploadCount);
            Assert.Equal(2, handler.ThumbnailUploadCount);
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
        public bool ReadChannel { get; private set; }
        public bool RejectThumbnail { get; set; }
        public int VideoUploadCount { get; private set; }
        public int ThumbnailUploadCount { get; private set; }
        public AuthenticationHeaderValue? Authorization { get; private set; }
        public string? UploadMetadataJson { get; private set; }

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
                        scope = YouTubeService.RequiredScopes,
                        token_type = "Bearer"
                    })
                });
            }

            Authorization = request.Headers.Authorization;
            if (request.Method == HttpMethod.Get &&
                uri.Contains("/youtube/v3/channels?", StringComparison.Ordinal))
            {
                ReadChannel = true;
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new
                        {
                            items = new[]
                            {
                                new
                                {
                                    id = "UC-test-channel",
                                    snippet = new
                                    {
                                        title = "Canal Educativo",
                                        thumbnails = new
                                        {
                                            high = new
                                            {
                                                url = "https://images.example.test/channel.jpg"
                                            }
                                        }
                                    }
                                }
                            }
                        })
                    });
            }

            if (request.Method == HttpMethod.Post &&
                uri.Contains("/videos?", StringComparison.Ordinal))
            {
                StartedResumableUpload = true;
                UploadMetadataJson = request.Content!
                    .ReadAsStringAsync(cancellationToken)
                    .GetAwaiter()
                    .GetResult();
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
                VideoUploadCount++;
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
                ThumbnailUploadCount++;
                if (RejectThumbnail)
                {
                    const string message =
                        "The authenticated user doesn't have permissions to upload and set custom video thumbnails.";
                    return Task.FromResult(
                        new HttpResponseMessage(HttpStatusCode.Forbidden)
                        {
                            Content = JsonContent.Create(new
                            {
                                error = new
                                {
                                    code = 403,
                                    message,
                                    errors = new[]
                                    {
                                        new
                                        {
                                            message,
                                            domain = "youtube.thumbnail",
                                            reason = "forbidden"
                                        }
                                    }
                                }
                            })
                        });
                }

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

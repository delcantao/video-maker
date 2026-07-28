using System.Net;
using System.Text;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class StockMediaServiceTests
{
    [Fact]
    public async Task PexelsResultStopsBeforePixabay()
    {
        var pexels = StubProvider.Returning("Pexels", Asset("Pexels", "1"));
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var service = CreateService([pexels, pixabay]);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Pexels", result?.Provider);
        Assert.Equal(1, pexels.CallCount);
        Assert.Equal(0, pixabay.CallCount);
    }

    [Fact]
    public async Task EmptyPexelsFallsBackToPixabay()
    {
        var pexels = StubProvider.Empty("Pexels");
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var service = CreateService([pexels, pixabay]);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Pixabay", result?.Provider);
        Assert.Equal(1, pexels.CallCount);
        Assert.Equal(1, pixabay.CallCount);
    }

    [Fact]
    public async Task RecoverablePexelsFailureFallsBackToPixabay()
    {
        var pexels = StubProvider.Throwing(
            "Pexels",
            new StockMediaProviderException("Pexels unavailable."));
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var service = CreateService([pexels, pixabay]);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Pixabay", result?.Provider);
        Assert.Equal(1, pixabay.CallCount);
    }

    [Fact]
    public async Task ReturnsNullWhenAllProvidersAreEmpty()
    {
        var service = CreateService(
            [StubProvider.Empty("Pexels"), StubProvider.Empty("Pixabay")]);

        var result = await service.FindMediaAsync(Request());

        Assert.Null(result);
    }

    [Fact]
    public async Task SelectionPrefersMatchingOrientation()
    {
        var horizontal = Asset("Pexels", "horizontal") with
        {
            MediaType = StockMediaType.Image,
            Width = 1_920,
            Height = 1_080
        };
        var vertical = Asset("Pexels", "vertical") with
        {
            MediaType = StockMediaType.Image,
            Width = 1_080,
            Height = 1_920,
            Rank = 2
        };
        var provider = StubProvider.Returning("Pexels", horizontal, vertical);
        var service = CreateService([provider]);

        var result = await service.FindMediaAsync(
            Request(StockMediaType.Image) with { Orientation = "9:16" });

        Assert.Equal("vertical", result?.ProviderAssetId);
    }

    [Fact]
    public async Task SelectionPrefersRequestedVideo()
    {
        var image = Asset("Pexels", "image") with
        {
            MediaType = StockMediaType.Image
        };
        var video = Asset("Pexels", "video") with
        {
            MediaType = StockMediaType.Video,
            Duration = TimeSpan.FromSeconds(7),
            Rank = 2
        };
        var provider = StubProvider.Returning("Pexels", image, video);
        var service = CreateService([provider]);

        var result = await service.FindMediaAsync(Request(StockMediaType.Video));

        Assert.Equal(StockMediaType.Video, result?.MediaType);
        Assert.Equal("video", result?.ProviderAssetId);
    }

    [Fact]
    public async Task VideoSearchFallsBackToImage()
    {
        var provider = new StubProvider(
            "Pexels",
            request => request.PreferredType == StockMediaType.Image
                ? Result("Pexels", Asset("Pexels", "image") with
                {
                    MediaType = StockMediaType.Image
                })
                : Result("Pexels"));
        var service = CreateService([provider]);

        var result = await service.FindMediaAsync(Request(StockMediaType.Video));

        Assert.Equal(StockMediaType.Image, result?.MediaType);
        Assert.Equal(2, provider.CallCount);
    }

    [Fact]
    public async Task DisabledProviderIsNotCalled()
    {
        var pexels = StubProvider.Returning("Pexels", Asset("Pexels", "1"));
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var options = RealOptions(
            new() { Name = "Pexels", Enabled = false, Priority = 1 },
            new() { Name = "Pixabay", Enabled = true, Priority = 2 });
        var service = CreateService([pexels, pixabay], options);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Pixabay", result?.Provider);
        Assert.Equal(0, pexels.CallCount);
        Assert.Equal(1, pixabay.CallCount);
    }

    [Fact]
    public async Task ConfiguredPriorityOverridesRegistrationOrder()
    {
        var pexels = StubProvider.Returning("Pexels", Asset("Pexels", "1"));
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var options = RealOptions(
            new() { Name = "Pexels", Enabled = true, Priority = 2 },
            new() { Name = "Pixabay", Enabled = true, Priority = 1 });
        var service = CreateService([pexels, pixabay], options);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Pixabay", result?.Provider);
        Assert.Equal(0, pexels.CallCount);
    }

    [Fact]
    public async Task CacheAvoidsRepeatedProviderSearch()
    {
        var pexels = StubProvider.Returning("Pexels", Asset("Pexels", "1"));
        var service = CreateService([pexels]);

        await service.FindMediaAsync(Request());
        await service.FindMediaAsync(Request());

        Assert.Equal(1, pexels.CallCount);
    }

    [Fact]
    public async Task RegenerationExcludesCurrentAssetWithoutBypassingCache()
    {
        var current = Asset("Pexels", "current");
        var alternative = Asset("Pexels", "alternative") with { Rank = 2 };
        var pexels = StubProvider.Returning(
            "Pexels",
            current,
            alternative);
        var service = CreateService([pexels]);

        var first = await service.FindMediaAsync(Request());
        var regenerated = await service.FindMediaAsync(
            Request() with
            {
                ExcludedAssets =
                [
                    new StockMediaAssetIdentity(
                        current.Provider,
                        current.ProviderAssetId)
                ]
            });

        Assert.Equal("current", first?.ProviderAssetId);
        Assert.Equal("alternative", regenerated?.ProviderAssetId);
        Assert.Equal(1, pexels.CallCount);
    }

    [Fact]
    public async Task VideoSelectionPrefersDurationClosestToTarget()
    {
        var provider = StubProvider.Returning(
            "Pexels",
            Asset("Pexels", "too-short") with
            {
                Duration = TimeSpan.FromSeconds(10),
                Rank = 1
            },
            Asset("Pexels", "close-short") with
            {
                Duration = TimeSpan.FromSeconds(11),
                Rank = 2
            },
            Asset("Pexels", "closest") with
            {
                Duration = TimeSpan.FromSeconds(12.8),
                Rank = 3
            },
            Asset("Pexels", "long") with
            {
                Duration = TimeSpan.FromSeconds(20),
                Rank = 4
            });
        var service = CreateService([provider]);

        var result = await service.FindMediaAsync(
            Request() with { TargetDurationSeconds = 12.2 });

        Assert.Equal("closest", result?.ProviderAssetId);
    }

    [Fact]
    public async Task ProviderWithOnlyShortVideosFallsBackToNextProvider()
    {
        var pexels = StubProvider.Returning(
            "Pexels",
            Asset("Pexels", "short") with
            {
                Duration = TimeSpan.FromSeconds(10)
            });
        var pixabay = StubProvider.Returning(
            "Pixabay",
            Asset("Pixabay", "long-enough") with
            {
                Duration = TimeSpan.FromSeconds(13)
            });
        var service = CreateService([pexels, pixabay]);

        var result = await service.FindMediaAsync(
            Request() with { TargetDurationSeconds = 12.2 });

        Assert.Equal("Pixabay", result?.Provider);
        Assert.Equal("long-enough", result?.ProviderAssetId);
        Assert.Equal(1, pexels.CallCount);
        Assert.Equal(1, pixabay.CallCount);
    }

    [Fact]
    public async Task FakeModeDoesNotCallRealProviders()
    {
        var pexels = StubProvider.Returning("Pexels", Asset("Pexels", "1"));
        var pixabay = StubProvider.Returning("Pixabay", Asset("Pixabay", "2"));
        var fake = StubProvider.Returning("Fake", Asset("Fake", "placeholder") with
        {
            MediaType = StockMediaType.Image
        });
        var options = RealOptions();
        options.Mode = "Fake";
        var service = CreateService([pexels, pixabay, fake], options);

        var result = await service.FindMediaAsync(Request());

        Assert.Equal("Fake", result?.Provider);
        Assert.Equal(0, pexels.CallCount);
        Assert.Equal(0, pixabay.CallCount);
        Assert.Equal(1, fake.CallCount);
    }

    [Fact]
    public async Task FakeModeWritesLocalAssetAndSourceManifest()
    {
        var root = Path.Combine(
            Path.GetTempPath(),
            "videomaker-stock-tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var storage = new LocalFileStorage(
                Options.Create(new AssetStorageOptions { RootPath = root }));
            var options = RealOptions();
            options.Mode = "Fake";
            options.DownloadAssets = true;
            var downloader = new StockMediaAssetDownloader(
                new HttpClient(new FailingHandler()),
                storage,
                Options.Create(options),
                NullLogger<StockMediaAssetDownloader>.Instance);
            var service = new StockMediaService(
                [new FakeStockMediaProvider(storage)],
                downloader,
                new MemoryCache(new MemoryCacheOptions()),
                Options.Create(options),
                NullLogger<StockMediaService>.Instance);
            var request = Request() with
            {
                ProjectId = Guid.NewGuid(),
                SceneId = Guid.NewGuid()
            };

            var result = await service.FindMediaAsync(request);

            Assert.Equal("Fake", result?.Provider);
            Assert.NotNull(result?.LocalPath);
            Assert.True(File.Exists(storage.GetAbsolutePath(result.LocalPath)));
            var manifest = storage.GetSceneFile(
                request.ProjectId.Value,
                request.SceneId.Value,
                "source.json");
            var manifestJson = await File.ReadAllTextAsync(
                storage.GetAbsolutePath(manifest));
            Assert.Contains("\"provider\": \"Fake\"", manifestJson);
            Assert.Contains("\"searchQuery\"", manifestJson);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task PexelsMapsCompleteSourceMetadata()
    {
        const string json =
            """
            {
              "photos": [{
                "id": 123456,
                "width": 1920,
                "height": 1080,
                "url": "https://www.pexels.com/photo/example-123456/",
                "photographer": "Ada Example",
                "photographer_url": "https://www.pexels.com/@ada",
                "src": {
                  "large2x": "https://images.pexels.com/photos/123456/example.jpeg",
                  "medium": "https://images.pexels.com/photos/123456/preview.jpeg"
                }
              }]
            }
            """;
        var provider = new PexelsStockMediaProvider(
            new HttpClient(new StaticResponseHandler(HttpStatusCode.OK, json)),
            Options.Create(new PexelsOptions
            {
                ApiKey = "secret-key",
                BaseUrl = "https://api.pexels.com"
            }));

        var result = await provider.SearchAsync(Request(StockMediaType.Image));
        var asset = Assert.Single(result.Assets);

        Assert.Equal("Pexels", asset.Provider);
        Assert.Equal("123456", asset.ProviderAssetId);
        Assert.Equal("Ada Example", asset.AuthorName);
        Assert.Equal("Pexels License", asset.LicenseName);
        Assert.Equal(
            "https://www.pexels.com/legal-pages/license/",
            asset.LicenseUrl);
        Assert.Equal("radio waves satellite communication", asset.SearchQuery);
        Assert.NotEqual(default, asset.RetrievedAt);
    }

    [Fact]
    public async Task PixabayMapsVideoAndAuthorMetadata()
    {
        const string json =
            """
            {
              "hits": [{
                "id": 654321,
                "pageURL": "https://pixabay.com/videos/example-654321/",
                "duration": 8,
                "user_id": 99,
                "user": "ExampleAuthor",
                "videos": {
                  "medium": {
                    "url": "https://cdn.pixabay.com/video/example.mp4",
                    "width": 1920,
                    "height": 1080,
                    "thumbnail": "https://cdn.pixabay.com/video/example.jpg"
                  }
                }
              }]
            }
            """;
        var provider = new PixabayStockMediaProvider(
            new HttpClient(new StaticResponseHandler(HttpStatusCode.OK, json)),
            Options.Create(new PixabayOptions
            {
                ApiKey = "secret-key",
                BaseUrl = "https://pixabay.com/api"
            }));

        var result = await provider.SearchAsync(Request(StockMediaType.Video));
        var asset = Assert.Single(result.Assets);

        Assert.Equal("654321", asset.ProviderAssetId);
        Assert.Equal(StockMediaType.Video, asset.MediaType);
        Assert.Equal("ExampleAuthor", asset.AuthorName);
        Assert.Equal(
            "https://pixabay.com/users/ExampleAuthor-99/",
            asset.AuthorUrl);
        Assert.Equal("Pixabay Content License", asset.LicenseName);
        Assert.Equal(TimeSpan.FromSeconds(8), asset.Duration);
    }

    [Fact]
    public async Task ApiKeyDoesNotAppearInErrorsOrStructuredLogs()
    {
        const string apiKey = "top-secret-api-key";
        var provider = new PixabayStockMediaProvider(
            new HttpClient(new StaticResponseHandler(HttpStatusCode.Unauthorized, "")),
            Options.Create(new PixabayOptions
            {
                ApiKey = apiKey,
                BaseUrl = "https://pixabay.com/api"
            }));
        var logger = new CaptureLogger<StockMediaService>();
        var service = CreateService(
            [provider],
            RealOptions(new StockMediaProviderRegistrationOptions
            {
                Name = "Pixabay",
                Enabled = true,
                Priority = 1
            }),
            logger);

        var result = await service.FindMediaAsync(Request());

        Assert.Null(result);
        Assert.DoesNotContain(
            apiKey,
            string.Join('\n', logger.Messages),
            StringComparison.Ordinal);
    }

    private static StockMediaService CreateService(
        IEnumerable<IStockMediaProvider> providers,
        StockMediaOptions? options = null,
        ILogger<StockMediaService>? logger = null) =>
        new(
            providers,
            new PassthroughDownloader(),
            new MemoryCache(new MemoryCacheOptions()),
            Options.Create(options ?? RealOptions(
                new() { Name = "Pexels", Enabled = true, Priority = 1 },
                new() { Name = "Pixabay", Enabled = true, Priority = 2 })),
            logger ?? NullLogger<StockMediaService>.Instance);

    private static StockMediaOptions RealOptions(
        params StockMediaProviderRegistrationOptions[] providers) => new()
    {
        Mode = "Real",
        DownloadAssets = false,
        FallbackToImage = true,
        Providers = providers.ToList()
    };

    private static StockMediaSearchRequest Request(
        StockMediaType preferredType = StockMediaType.Video) => new()
    {
        Query = "radio waves satellite communication",
        PreferredType = preferredType,
        AllowImages = true,
        AllowVideos = true,
        Orientation = "16:9",
        TargetDurationSeconds = 6
    };

    private static StockMediaAsset Asset(string provider, string id) => new()
    {
        Provider = provider,
        ProviderAssetId = id,
        MediaType = StockMediaType.Video,
        SourceUrl = $"https://example.test/source/{id}",
        DownloadUrl = $"https://example.test/download/{id}.mp4",
        AuthorName = "Test Author",
        LicenseName = $"{provider} License",
        LicenseUrl = $"https://example.test/{provider}/license",
        Width = 1_920,
        Height = 1_080,
        Duration = TimeSpan.FromSeconds(6),
        SearchQuery = "radio waves satellite communication",
        RetrievedAt = DateTimeOffset.UtcNow
    };

    private static StockMediaSearchResult Result(
        string provider,
        params StockMediaAsset[] assets) => new()
    {
        Provider = provider,
        Assets = assets
    };

    private sealed class StubProvider(
        string name,
        Func<StockMediaSearchRequest, StockMediaSearchResult> response)
        : IStockMediaProvider
    {
        public string Name { get; } = name;
        public int CallCount { get; private set; }

        public Task<StockMediaSearchResult> SearchAsync(
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            CallCount++;
            return Task.FromResult(response(request));
        }

        public static StubProvider Empty(string name) =>
            new(name, _ => Result(name));

        public static StubProvider Returning(
            string name,
            params StockMediaAsset[] assets) =>
            new(name, _ => Result(name, assets));

        public static StubProvider Throwing(string name, Exception exception) =>
            new(name, _ => throw exception);
    }

    private sealed class PassthroughDownloader : IStockMediaAssetDownloader
    {
        public Task<StockMediaAsset> PrepareAsync(
            StockMediaAsset asset,
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(asset);
    }

    private sealed class StaticResponseHandler(
        HttpStatusCode statusCode,
        string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(content, Encoding.UTF8, "application/json")
            });
    }

    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException(
                "HTTP should not be called in Fake mode.");
    }

    private sealed class CaptureLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
            if (exception is not null)
            {
                Messages.Add(exception.Message);
            }
        }
    }
}

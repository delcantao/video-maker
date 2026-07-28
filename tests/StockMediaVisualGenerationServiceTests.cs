using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class StockMediaVisualGenerationServiceTests
{
    [Fact]
    public async Task VideoAdapterRequestsOnlyStockVideoAndPreservesSource()
    {
        var source = Asset(StockMediaType.Video) with
        {
            Duration = TimeSpan.FromSeconds(12)
        };
        var stockMedia = new CapturingStockMediaService(source);
        var service = new StockMediaVideoGenerationService(stockMedia);
        var projectId = Guid.NewGuid();
        var sceneId = Guid.NewGuid();
        var excluded = new StockMediaAssetIdentity("Pexels", "already-used");

        var result = await service.GenerateAsync(
            new VideoGenerationRequest
            {
                ProjectId = projectId,
                SceneId = sceneId,
                Prompt = "solar panels renewable energy",
                DurationSeconds = 8,
                TargetDurationSeconds = 7.6,
                AspectRatio = "9:16",
                ExcludedStockMediaAssets = [excluded]
            },
            CancellationToken.None);

        Assert.NotNull(stockMedia.Request);
        Assert.Equal(StockMediaType.Video, stockMedia.Request.PreferredType);
        Assert.True(stockMedia.Request.AllowVideos);
        Assert.False(stockMedia.Request.AllowImages);
        Assert.Equal("9:16", stockMedia.Request.Orientation);
        Assert.Equal(30, stockMedia.Request.MaxResults);
        Assert.Equal(7.6, stockMedia.Request.TargetDurationSeconds);
        Assert.Contains(excluded, stockMedia.Request.ExcludedAssets);
        Assert.Equal(source.LocalPath, result.VideoFilePath);
        Assert.Equal(source.ProviderAssetId, result.ExternalJobId);
        Assert.Equal(source, result.SourceAsset);
        Assert.Equal(12, result.DurationSeconds);
    }

    [Fact]
    public async Task ImageAdapterRequestsOnlyStockImageAndPreservesSource()
    {
        var source = Asset(StockMediaType.Image);
        var stockMedia = new CapturingStockMediaService(source);
        var service = new StockMediaImageGenerationService(stockMedia);

        var result = await service.GenerateAsync(
            new ImageGenerationRequest
            {
                ProjectId = Guid.NewGuid(),
                SceneId = Guid.NewGuid(),
                Prompt = "forest canopy sunlight",
                AspectRatio = "16:9"
            },
            CancellationToken.None);

        Assert.NotNull(stockMedia.Request);
        Assert.Equal(StockMediaType.Image, stockMedia.Request.PreferredType);
        Assert.True(stockMedia.Request.AllowImages);
        Assert.False(stockMedia.Request.AllowVideos);
        Assert.Equal("16:9", stockMedia.Request.Orientation);
        Assert.Equal(source.LocalPath, result.ImageFilePath);
        Assert.Equal(source.ProviderAssetId, result.ExternalJobId);
        Assert.Equal(source, result.SourceAsset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AdapterFailsClearlyWhenNoMatchingMediaExists(bool video)
    {
        var stockMedia = new CapturingStockMediaService(null);

        var error = video
            ? await Assert.ThrowsAsync<ProviderException>(() =>
                new StockMediaVideoGenerationService(stockMedia).GenerateAsync(
                    new VideoGenerationRequest
                    {
                        ProjectId = Guid.NewGuid(),
                        SceneId = Guid.NewGuid(),
                        Prompt = "missing video",
                        DurationSeconds = 5
                    },
                    CancellationToken.None))
            : await Assert.ThrowsAsync<ProviderException>(() =>
                new StockMediaImageGenerationService(stockMedia).GenerateAsync(
                    new ImageGenerationRequest
                    {
                        ProjectId = Guid.NewGuid(),
                        SceneId = Guid.NewGuid(),
                        Prompt = "missing image"
                    },
                    CancellationToken.None));

        Assert.True(error.IsTransient);
        Assert.Contains("banco de mídia", error.UserMessage);
    }

    private static StockMediaAsset Asset(StockMediaType mediaType) => new()
    {
        Provider = "Pexels",
        ProviderAssetId = "12345",
        MediaType = mediaType,
        SourceUrl = "https://www.pexels.com/example/12345",
        DownloadUrl = "https://images.pexels.com/example",
        LocalPath = mediaType == StockMediaType.Video
            ? "projects/test/scenes/test/stock-pexels-12345.mp4"
            : "projects/test/scenes/test/stock-pexels-12345.jpg",
        SearchQuery = "renewable energy",
        RetrievedAt = DateTimeOffset.UtcNow
    };

    private sealed class CapturingStockMediaService(StockMediaAsset? result)
        : IStockMediaService
    {
        public StockMediaSearchRequest? Request { get; private set; }

        public Task<StockMediaAsset?> FindMediaAsync(
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult(result);
        }
    }
}

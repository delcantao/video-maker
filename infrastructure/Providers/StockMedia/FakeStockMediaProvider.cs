using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FakeStockMediaProvider(
    LocalFileStorage storage) : IStockMediaProvider
{
    public string Name => "Fake";

    public async Task<StockMediaSearchResult> SearchAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.ProjectId is null || request.SceneId is null)
        {
            return new StockMediaSearchResult
            {
                Provider = Name,
                Assets = []
            };
        }

        var relativePath = storage.GetSceneFile(
            request.ProjectId.Value,
            request.SceneId.Value,
            "stock-fake.png");
        await PlaceholderMedia.CreateImageAsync(
            storage.PrepareFile(relativePath),
            request.Query,
            cancellationToken);
        var now = DateTimeOffset.UtcNow;
        return new StockMediaSearchResult
        {
            Provider = Name,
            Assets =
            [
                new StockMediaAsset
                {
                    Provider = Name,
                    ProviderAssetId = "placeholder",
                    MediaType = StockMediaType.Image,
                    SourceUrl = "local://fake-stock/placeholder",
                    DownloadUrl = "local://fake-stock/placeholder",
                    AuthorName = "AI Video Factory",
                    LicenseName = "Local development asset",
                    Width = 960,
                    Height = 540,
                    LocalPath = relativePath,
                    StorageKey = relativePath,
                    SearchQuery = request.Query,
                    SceneId = request.SceneId.Value.ToString(),
                    RetrievedAt = now,
                    DownloadedAt = now
                }
            ]
        };
    }
}

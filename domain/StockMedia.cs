namespace VideoMaker.Domain;

public enum StockMediaType
{
    Image,
    Video
}

public sealed record StockMediaSearchRequest
{
    public required string Query { get; init; }
    public StockMediaType? PreferredType { get; init; }
    public bool AllowImages { get; init; } = true;
    public bool AllowVideos { get; init; } = true;
    public string? Orientation { get; init; }
    public int MaxResults { get; init; } = 10;
    public Guid? ProjectId { get; init; }
    public Guid? SceneId { get; init; }
    public double? TargetDurationSeconds { get; init; }
    public IReadOnlyCollection<StockMediaAssetIdentity> ExcludedAssets
    {
        get;
        init;
    } = [];
}

public sealed record StockMediaAssetIdentity(
    string Provider,
    string ProviderAssetId);

public sealed record StockMediaAsset
{
    public required string Provider { get; init; }
    public required string ProviderAssetId { get; init; }
    public required StockMediaType MediaType { get; init; }
    public required string SourceUrl { get; init; }
    public required string DownloadUrl { get; init; }
    public string? PreviewUrl { get; init; }
    public string? AuthorName { get; init; }
    public string? AuthorUrl { get; init; }
    public string? LicenseName { get; init; }
    public string? LicenseUrl { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public TimeSpan? Duration { get; init; }
    public string? LocalPath { get; init; }
    public string? StorageKey { get; init; }
    public required string SearchQuery { get; init; }
    public string? SceneId { get; init; }
    public int Rank { get; init; }
    public DateTimeOffset RetrievedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DownloadedAt { get; init; }
}

public sealed record StockMediaSearchResult
{
    public required string Provider { get; init; }
    public IReadOnlyList<StockMediaAsset> Assets { get; init; } = [];
}

public interface IStockMediaProvider
{
    string Name { get; }

    Task<StockMediaSearchResult> SearchAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default);
}

public interface IStockMediaService
{
    Task<StockMediaAsset?> FindMediaAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default);
}

public interface IStockMediaImageAnimator
{
    Task<VideoGenerationResult?> TryAnimateAsync(
        StockMediaAsset source,
        VideoGenerationRequest request,
        CancellationToken cancellationToken = default);
}

public interface IStockMediaAssetDownloader
{
    Task<StockMediaAsset> PrepareAsync(
        StockMediaAsset asset,
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class StockMediaProviderException(
    string userMessage,
    bool isRecoverable = true,
    Exception? innerException = null)
    : Exception(userMessage, innerException)
{
    public string UserMessage { get; } = userMessage;
    public bool IsRecoverable { get; } = isRecoverable;
}

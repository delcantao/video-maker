using System.Diagnostics;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class StockMediaService(
    IEnumerable<IStockMediaProvider> providers,
    IStockMediaAssetDownloader downloader,
    IMemoryCache cache,
    IOptions<StockMediaOptions> options,
    ILogger<StockMediaService> logger) : IStockMediaService
{
    private readonly IReadOnlyList<IStockMediaProvider> _providers = providers.ToArray();
    private readonly StockMediaOptions _options = options.Value;

    public async Task<StockMediaAsset?> FindMediaAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return null;
        }

        var normalizedQuery = StockMediaQuery.Normalize(request.Query);
        if (string.IsNullOrWhiteSpace(normalizedQuery))
        {
            logger.LogWarning(
                "Stock media search skipped because the normalized query is empty. SceneId: {SceneId}",
                request.SceneId);
            return null;
        }

        var normalizedRequest = request with
        {
            Query = normalizedQuery,
            MaxResults = Math.Clamp(request.MaxResults, 1, 80)
        };
        logger.LogInformation(
            "Stock media search started. Query: {Query}, PreferredType: {PreferredType}, SceneId: {SceneId}",
            normalizedQuery,
            normalizedRequest.PreferredType,
            request.SceneId);

        if (_options.Mode.Equals("Fake", StringComparison.OrdinalIgnoreCase))
        {
            var fake = _providers.FirstOrDefault(provider =>
                provider.Name.Equals("Fake", StringComparison.OrdinalIgnoreCase));
            if (fake is null)
            {
                logger.LogWarning("Stock media Fake mode is active, but no Fake provider is registered.");
                return null;
            }

            return await SearchProviderAsync(
                fake,
                normalizedRequest with
                {
                    PreferredType = StockMediaType.Image,
                    AllowImages = true,
                    AllowVideos = false
                },
                isFallback: false,
                cancellationToken);
        }

        if (!_options.Mode.Equals("Real", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "StockMedia:Mode deve ser Fake ou Real.");
        }

        var preferredType = normalizedRequest.PreferredType
            ?? ParsePreferredType(_options.PreferredMediaType);
        var types = new List<StockMediaType> { preferredType };
        if (preferredType == StockMediaType.Video &&
            _options.FallbackToImage &&
            normalizedRequest.AllowImages)
        {
            types.Add(StockMediaType.Image);
        }

        var configuredProviders = _options.Providers
            .Where(provider => provider.Enabled)
            .OrderBy(provider => provider.Priority)
            .ThenBy(provider => provider.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        foreach (var mediaType in types)
        {
            if (mediaType == StockMediaType.Video && !normalizedRequest.AllowVideos ||
                mediaType == StockMediaType.Image && !normalizedRequest.AllowImages)
            {
                continue;
            }

            foreach (var registration in configuredProviders)
            {
                var provider = _providers.FirstOrDefault(candidate =>
                    candidate.Name.Equals(
                        registration.Name,
                        StringComparison.OrdinalIgnoreCase));
                if (provider is null)
                {
                    logger.LogWarning(
                        "Configured stock media provider is not registered. Provider: {Provider}",
                        registration.Name);
                    continue;
                }

                var selected = await SearchProviderAsync(
                    provider,
                    normalizedRequest with
                    {
                        PreferredType = mediaType,
                        AllowImages = mediaType == StockMediaType.Image,
                        AllowVideos = mediaType == StockMediaType.Video
                    },
                    isFallback: mediaType != preferredType || registration.Priority > 1,
                    cancellationToken);
                if (selected is not null)
                {
                    return selected;
                }
            }
        }

        logger.LogInformation(
            "Stock media search returned no usable result. Query: {Query}, SceneId: {SceneId}",
            normalizedQuery,
            request.SceneId);
        return null;
    }

    private async Task<StockMediaAsset?> SearchProviderAsync(
        IStockMediaProvider provider,
        StockMediaSearchRequest request,
        bool isFallback,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var result = await SearchCachedAsync(provider, request, cancellationToken);
            logger.LogInformation(
                "Stock media provider searched. Provider: {Provider}, ResultCount: {ResultCount}, ElapsedMs: {ElapsedMs}",
                provider.Name,
                result.Assets.Count,
                stopwatch.ElapsedMilliseconds);
            var selected = SelectBest(result.Assets, request);
            if (selected is null)
            {
                return null;
            }

            selected = selected with
            {
                SearchQuery = request.Query,
                SceneId = request.SceneId?.ToString()
            };
            if (_options.DownloadAssets || selected.LocalPath is not null)
            {
                selected = await downloader.PrepareAsync(
                    selected,
                    request,
                    cancellationToken);
            }

            logger.LogInformation(
                "Stock media selected. Provider: {Provider}, AssetId: {AssetId}, SceneId: {SceneId}, Fallback: {Fallback}",
                selected.Provider,
                selected.ProviderAssetId,
                request.SceneId,
                isFallback);
            return selected;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (StockMediaProviderException exception)
        {
            logger.LogWarning(
                exception,
                "Stock media provider failed. Provider: {Provider}, Recoverable: {Recoverable}, ElapsedMs: {ElapsedMs}",
                provider.Name,
                exception.IsRecoverable,
                stopwatch.ElapsedMilliseconds);
            return null;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Unexpected stock media provider failure. Provider: {Provider}, ElapsedMs: {ElapsedMs}",
                provider.Name,
                stopwatch.ElapsedMilliseconds);
            return null;
        }
    }

    private async Task<StockMediaSearchResult> SearchCachedAsync(
        IStockMediaProvider provider,
        StockMediaSearchRequest request,
        CancellationToken cancellationToken)
    {
        var cacheKey = string.Join(
            ':',
            "stock-media",
            provider.Name.ToLowerInvariant(),
            request.PreferredType?.ToString().ToLowerInvariant() ?? "any",
            StockMediaQuery.NormalizeOrientation(request.Orientation),
            request.MaxResults,
            request.Query.Replace(' ', '-'));
        if (cache.TryGetValue(cacheKey, out StockMediaSearchResult? cached) &&
            cached is not null)
        {
            return cached;
        }

        var result = await provider.SearchAsync(request, cancellationToken);
        cache.Set(
            cacheKey,
            result,
            TimeSpan.FromMinutes(Math.Clamp(_options.CacheMinutes, 1, 10_080)));
        return result;
    }

    private StockMediaAsset? SelectBest(
        IReadOnlyList<StockMediaAsset> assets,
        StockMediaSearchRequest request)
    {
        var targetRatio = StockMediaQuery.TargetRatio(request.Orientation);
        var vertical =
            StockMediaQuery.NormalizeOrientation(request.Orientation) == "vertical";
        var minimumWidth = vertical ? _options.MinimumHeight : _options.MinimumWidth;
        var minimumHeight = vertical ? _options.MinimumWidth : _options.MinimumHeight;

        return assets
            .Where(asset =>
                Uri.TryCreate(asset.SourceUrl, UriKind.Absolute, out _) &&
                Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out _))
            .Select(asset => new
            {
                Asset = asset,
                Score = Score(
                    asset,
                    request,
                    targetRatio,
                    minimumWidth,
                    minimumHeight)
            })
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Asset.Rank)
            .ThenBy(item => item.Asset.ProviderAssetId, StringComparer.Ordinal)
            .Select(item => item.Asset)
            .FirstOrDefault();
    }

    private static double Score(
        StockMediaAsset asset,
        StockMediaSearchRequest request,
        double targetRatio,
        int minimumWidth,
        int minimumHeight)
    {
        var score = asset.MediaType == request.PreferredType ? 10_000d : 0d;
        if (asset.Width is > 0 && asset.Height is > 0)
        {
            var ratio = asset.Width.Value / (double)asset.Height.Value;
            score += Math.Max(0, 2_000 - Math.Abs(ratio - targetRatio) * 2_000);
            if (asset.Width >= minimumWidth && asset.Height >= minimumHeight)
            {
                score += 1_000;
            }
        }

        if (asset.MediaType == StockMediaType.Video &&
            request.TargetDurationSeconds is > 0 &&
            asset.Duration is not null)
        {
            var difference = Math.Abs(
                asset.Duration.Value.TotalSeconds -
                request.TargetDurationSeconds.Value);
            score += Math.Max(0, 500 - difference * 40);
        }

        score += Math.Max(0, 100 - asset.Rank);
        return score;
    }

    private static StockMediaType ParsePreferredType(string value) =>
        value.Equals("Image", StringComparison.OrdinalIgnoreCase)
            ? StockMediaType.Image
            : StockMediaType.Video;
}

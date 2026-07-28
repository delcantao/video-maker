using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class StockMediaVideoGenerationService(
    IStockMediaService stockMedia) : IVideoGenerationService
{
    public async Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var asset = await stockMedia.FindMediaAsync(
            new StockMediaSearchRequest
            {
                Query = request.Prompt,
                PreferredType = StockMediaType.Video,
                AllowVideos = true,
                AllowImages = false,
                Orientation = request.AspectRatio,
                MaxResults = 30,
                ProjectId = request.ProjectId,
                SceneId = request.SceneId,
                TargetDurationSeconds =
                    request.TargetDurationSeconds ??
                    request.DurationSeconds,
                ExcludedAssets = request.ExcludedStockMediaAssets
            },
            cancellationToken);

        if (asset is null ||
            asset.MediaType != StockMediaType.Video ||
            string.IsNullOrWhiteSpace(asset.LocalPath))
        {
            throw new ProviderException(
                "Nenhum vídeo de banco de mídia foi encontrado para esta cena.",
                isTransient: true);
        }

        return new VideoGenerationResult
        {
            VideoFilePath = asset.LocalPath,
            Provider = asset.Provider,
            Model = "stock-video",
            ExternalJobId = asset.ProviderAssetId,
            DurationSeconds = Math.Max(
                1,
                (int)Math.Ceiling(
                    asset.Duration?.TotalSeconds ?? request.DurationSeconds)),
            SourceAsset = asset
        };
    }
}

public sealed class StockMediaImageGenerationService(
    IStockMediaService stockMedia) : IImageGenerationService
{
    public async Task<ImageGenerationResult> GenerateAsync(
        ImageGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var asset = await stockMedia.FindMediaAsync(
            new StockMediaSearchRequest
            {
                Query = request.Prompt,
                PreferredType = StockMediaType.Image,
                AllowVideos = false,
                AllowImages = true,
                Orientation = request.AspectRatio,
                MaxResults = 10,
                ProjectId = request.ProjectId,
                SceneId = request.SceneId,
                ExcludedAssets = request.ExcludedStockMediaAssets
            },
            cancellationToken);

        if (asset is null ||
            asset.MediaType != StockMediaType.Image ||
            string.IsNullOrWhiteSpace(asset.LocalPath))
        {
            throw new ProviderException(
                "Nenhuma imagem de banco de mídia foi encontrada para esta cena.",
                isTransient: true);
        }

        return new ImageGenerationResult
        {
            ImageFilePath = asset.LocalPath,
            Provider = asset.Provider,
            Model = "stock-image",
            ExternalJobId = asset.ProviderAssetId,
            SourceAsset = asset
        };
    }
}

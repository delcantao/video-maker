using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ViduStockMediaImageAnimator(
    ViduQ2VideoGenerationService vidu,
    IOptions<StockMediaOptions> stockMediaOptions,
    IOptions<AiVideoGenerationOptions> aiVideoOptions,
    ILogger<ViduStockMediaImageAnimator> logger)
    : IStockMediaImageAnimator
{
    private readonly StockMediaImageFallbackAnimationOptions _options =
        stockMediaOptions.Value.ImageFallbackAnimation;
    private readonly AiVideoGenerationOptions _aiVideoOptions =
        aiVideoOptions.Value;

    public async Task<VideoGenerationResult?> TryAnimateAsync(
        StockMediaAsset source,
        VideoGenerationRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled ||
            !_options.Provider.Equals(
                "ViduQ2",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (!_aiVideoOptions.Enabled ||
            !_aiVideoOptions.Provider.Equals(
                "ViduQ2",
                StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(_aiVideoOptions.ApiKey))
        {
            logger.LogInformation(
                "A imagem {Provider}/{AssetId} da cena {SceneId} permanecerá " +
                "estática porque o Vidu image-to-video não está habilitado " +
                "ou sua chave não está configurada.",
                source.Provider,
                source.ProviderAssetId,
                request.SceneId);
            return null;
        }

        if (string.IsNullOrWhiteSpace(request.FirstFrameImagePath))
        {
            logger.LogWarning(
                "A imagem {Provider}/{AssetId} não possui arquivo local e não " +
                "pode ser animada pelo Vidu.",
                source.Provider,
                source.ProviderAssetId);
            return null;
        }

        var targetDuration =
            request.TargetDurationSeconds ??
            request.DurationSeconds;
        if (targetDuration > VideoDuration.ViduQ2MaximumSeconds)
        {
            logger.LogInformation(
                "A imagem {Provider}/{AssetId} da cena {SceneId} permanecerá " +
                "estática porque a narração dura {Duration:0.0}s e o Vidu Q2 " +
                "gera no máximo {MaximumDuration}s.",
                source.Provider,
                source.ProviderAssetId,
                request.SceneId,
                targetDuration,
                VideoDuration.ViduQ2MaximumSeconds);
            return null;
        }

        try
        {
            var result = await vidu.GenerateAsync(
                request,
                cancellationToken);
            result.SourceAsset = source;
            return result;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "O Vidu não conseguiu animar a imagem {Provider}/{AssetId} " +
                "da cena {SceneId}; a imagem estática será usada.",
                source.Provider,
                source.ProviderAssetId,
                request.SceneId);
            return null;
        }
    }
}

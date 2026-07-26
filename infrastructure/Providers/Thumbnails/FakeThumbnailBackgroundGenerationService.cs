using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FakeThumbnailBackgroundGenerationService(
    IOptions<AiProviderOptions> aiOptions) : IThumbnailBackgroundGenerationService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, aiOptions.Value.Fake.DelayMilliseconds);

    public async Task<ThumbnailBackgroundGenerationResult> GenerateAsync(
        ThumbnailBackgroundGenerationRequest request,
        CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }

        return new ThumbnailBackgroundGenerationResult
        {
            ImageBytes = await PlaceholderMedia.CreateImageBytesAsync(
                request.Prompt,
                request.Width,
                request.Height,
                cancellationToken),
            Provider = "Fake",
            Model = "fake-thumbnail-background"
        };
    }
}

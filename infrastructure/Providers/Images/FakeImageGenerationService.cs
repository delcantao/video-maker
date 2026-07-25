using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.Providers.Images;

public sealed class FakeImageGenerationService(
    LocalFileStorage storage,
    IOptions<AiProviderOptions> options) : IImageGenerationService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, options.Value.Fake.DelayMilliseconds);

    public async Task<ImageGenerationResult> GenerateAsync(
        ImageGenerationRequest request,
        CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }

        var relativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "visual.png");
        await PlaceholderMedia.CreateImageAsync(
            storage.PrepareFile(relativePath),
            request.Prompt,
            cancellationToken);
        return new ImageGenerationResult
        {
            ImageFilePath = relativePath,
            Provider = "Fake",
            Model = "fake-image"
        };
    }
}

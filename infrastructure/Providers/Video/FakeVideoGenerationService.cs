using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FakeVideoGenerationService(
    LocalFileStorage storage,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<FfmpegOptions> ffmpegOptions,
    ILogger<FakeVideoGenerationService> logger) : IVideoGenerationService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, aiOptions.Value.Fake.DelayMilliseconds);

    public async Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }

        var duration = VideoDuration.NormalizeForVeo(request.DurationSeconds);
        var vertical = request.AspectRatio.Equals("9:16", StringComparison.Ordinal);
        var size = vertical ? "720x1280" : "1280x720";
        var relativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "visual.mp4");
        var absolutePath = storage.PrepareFile(relativePath);
        var durationText = duration.ToString(CultureInfo.InvariantCulture);

        await FfmpegProcess.RunAsync(
            ffmpegOptions.Value.ExecutablePath,
            [
                "-y",
                "-f", "lavfi",
                "-i", $"color=c=0x181a2a:s={size}:r=25:d={durationText}",
                "-vf", $"fade=t=in:st=0:d=0.25,fade=t=out:st={duration - 0.25}:d=0.25",
                "-an",
                "-c:v", "libx264",
                "-preset", "veryfast",
                "-pix_fmt", "yuv420p",
                "-movflags", "+faststart",
                absolutePath
            ],
            logger,
            cancellationToken);

        return new VideoGenerationResult
        {
            VideoFilePath = relativePath,
            Provider = "Fake",
            Model = "fake-video",
            DurationSeconds = duration
        };
    }
}

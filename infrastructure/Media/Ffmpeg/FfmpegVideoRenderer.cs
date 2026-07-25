using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FfmpegVideoRenderer(
    LocalFileStorage storage,
    IOptions<FfmpegOptions> ffmpegOptions,
    ILogger<FfmpegVideoRenderer> logger) : IVideoRenderer
{
    private readonly FfmpegOptions _options = ffmpegOptions.Value;

    public async Task<string> RenderAsync(
        VideoProject project,
        IReadOnlyList<Scene> scenes,
        CancellationToken cancellationToken)
    {
        if (scenes.Count == 0)
        {
            throw new InvalidOperationException("O projeto ainda não possui cenas.");
        }

        var workMarker = storage.GetProjectFile(
            project.Id,
            "output",
            "render-work/.marker");
        var workPath = Path.GetDirectoryName(storage.PrepareFile(workMarker))
            ?? throw new InvalidOperationException("Diretório de renderização inválido.");
        if (Directory.Exists(workPath))
        {
            Directory.Delete(workPath, recursive: true);
        }

        Directory.CreateDirectory(workPath);
        var clips = new List<string>();

        foreach (var scene in scenes.OrderBy(x => x.Order))
        {
            var visual = scene.Assets
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault(x => x.Type is AssetType.Image or AssetType.Video)
                ?? throw new InvalidOperationException($"A cena {scene.Order} não possui mídia visual.");
            var audio = scene.Assets
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault(x => x.Type == AssetType.Audio)
                ?? throw new InvalidOperationException($"A cena {scene.Order} não possui áudio.");
            var subtitle = scene.Assets
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault(x => x.Type == AssetType.Subtitle);

            var clipPath = Path.Combine(workPath, $"scene-{scene.Order:000}.mp4");
            var renderDuration = scene.AudioDurationSeconds ?? scene.DurationSeconds;
            if (scene.VideoDurationSeconds is not null &&
                renderDuration - scene.VideoDurationSeconds.Value > 1.5)
            {
                throw new InvalidOperationException(
                    $"A narração da cena {scene.Order} excede o vídeo em mais de 1,5 segundo.");
            }

            var duration = renderDuration.ToString("0.###", CultureInfo.InvariantCulture);
            var fadeOutStart = Math.Max(0, renderDuration - 0.25)
                .ToString("0.###", CultureInfo.InvariantCulture);
            var visualPath = storage.GetAbsolutePath(visual.FilePath);
            var audioPath = storage.GetAbsolutePath(audio.FilePath);

            var arguments = new List<string> { "-y" };
            if (visual.Type == AssetType.Image)
            {
                arguments.AddRange(["-loop", "1", "-framerate", "25"]);
            }
            else if (Path.GetExtension(visualPath).Equals(
                         ".gif",
                         StringComparison.OrdinalIgnoreCase))
            {
                arguments.AddRange(["-stream_loop", "-1"]);
            }

            arguments.AddRange(["-i", visualPath, "-i", audioPath]);
            var filter =
                $"scale={_options.Width}:{_options.Height}:force_original_aspect_ratio=decrease," +
                $"pad={_options.Width}:{_options.Height}:(ow-iw)/2:(oh-ih)/2:color=0x0e1018," +
                "setsar=1";
            if (visual.Type == AssetType.Video)
            {
                filter += ",tpad=stop_mode=clone:stop_duration=1.5";
            }

            filter += "," +
                "fade=t=in:st=0:d=0.25," +
                $"fade=t=out:st={fadeOutStart}:d=0.25";

            if (subtitle is not null)
            {
                filter += $",subtitles=filename='{EscapeFilterPath(storage.GetAbsolutePath(subtitle.FilePath))}'" +
                          ":force_style='FontName=Arial,FontSize=22,PrimaryColour=&H00FFFFFF," +
                          "OutlineColour=&H70000000,BorderStyle=3,Outline=1,Shadow=0,MarginV=36'";
            }

            arguments.AddRange([
                "-t", duration,
                "-vf", filter,
                "-c:v", "libx264",
                "-preset", "veryfast",
                "-pix_fmt", "yuv420p",
                "-c:a", "aac",
                "-b:a", "128k",
                "-shortest",
                clipPath
            ]);
            await FfmpegProcess.RunAsync(
                _options.ExecutablePath,
                arguments,
                logger,
                cancellationToken);
            clips.Add(clipPath);
        }

        var concatPath = Path.Combine(workPath, "clips.txt");
        var concatLines = clips.Select(path => $"file '{path.Replace("'", "'\\''")}'");
        await File.WriteAllLinesAsync(concatPath, concatLines, cancellationToken);

        var finalName = storage.GetProjectFile(project.Id, "output", "final.mp4");
        var finalPath = storage.PrepareFile(finalName);
        await FfmpegProcess.RunAsync(
            _options.ExecutablePath,
            [
                "-y",
                "-f", "concat",
                "-safe", "0",
                "-i", concatPath,
                "-c", "copy",
                "-movflags", "+faststart",
                finalPath
            ],
            logger,
            cancellationToken);

        return finalName;
    }

    private static string EscapeFilterPath(string path) =>
        path.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");

}

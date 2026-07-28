using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FfmpegVideoRenderer(
    LocalFileStorage storage,
    IOptions<FfmpegOptions> ffmpegOptions,
    IOptions<ThumbnailOptions> thumbnailOptions,
    BackgroundMusicPlaylistSelector musicSelector,
    ILogger<FfmpegVideoRenderer> logger) : IVideoRenderer
{
    private static readonly HashSet<string> AllowedTransitions =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "fade",
            "fadeblack",
            "fadewhite",
            "dissolve",
            "smoothleft",
            "smoothright",
            "smoothup",
            "smoothdown"
        };

    private readonly FfmpegOptions _options = ffmpegOptions.Value;
    private readonly ThumbnailOptions _thumbnailOptions =
        thumbnailOptions.Value;

    public async Task<string> RenderAsync(
        VideoProject project,
        IReadOnlyList<Scene> scenes,
        CancellationToken cancellationToken)
    {
        if (scenes.Count == 0)
        {
            throw new InvalidOperationException("O projeto ainda não possui cenas.");
        }

        var orderedScenes = scenes.OrderBy(scene => scene.Order).ToArray();
        var width = project.OutputWidth.GetValueOrDefault(_options.Width);
        var height = project.OutputHeight.GetValueOrDefault(_options.Height);
        var hasShortsIntro =
            project.Kind == ProjectKind.YouTubeShort &&
            _options.ShortsIntro.Enabled;
        var timelineClipCount =
            orderedScenes.Length +
            (hasShortsIntro ? 1 : 0);
        var transitionEnabled =
            _options.Transition.Enabled &&
            timelineClipCount > 1;
        var transitionType = ResolveTransitionType(transitionEnabled);
        var transitionDuration = ResolveTransitionDuration(
            orderedScenes,
            transitionEnabled);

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
        var clips = new List<RenderedSceneClip>();
        if (hasShortsIntro)
        {
            clips.Add(await CreateShortsIntroClipAsync(
                workPath,
                width,
                height,
                transitionEnabled ? transitionDuration : 0,
                cancellationToken));
        }

        for (var index = 0; index < orderedScenes.Length; index++)
        {
            var scene = orderedScenes[index];
            var visual = scene.Assets
                .OrderByDescending(asset => asset.CreatedAt)
                .FirstOrDefault(asset => asset.Type is AssetType.Image or AssetType.Video)
                ?? throw new InvalidOperationException(
                    $"A cena {scene.Order} não possui mídia visual.");
            var audio = scene.Assets
                .OrderByDescending(asset => asset.CreatedAt)
                .FirstOrDefault(asset => asset.Type == AssetType.Audio)
                ?? throw new InvalidOperationException(
                    $"A cena {scene.Order} não possui áudio.");
            var subtitle = project.BurnSubtitles
                ? scene.Assets
                    .OrderByDescending(asset => asset.CreatedAt)
                    .FirstOrDefault(asset => asset.Type == AssetType.Subtitle)
                : null;

            var renderDuration = scene.AudioDurationSeconds ?? scene.DurationSeconds;
            if (scene.VideoDurationSeconds is not null &&
                renderDuration - scene.VideoDurationSeconds.Value > 1.5)
            {
                throw new InvalidOperationException(
                    $"A narração da cena {scene.Order} excede o vídeo em mais de 1,5 segundo.");
            }

            var hasNextScene = index + 1 < orderedScenes.Length;
            var visualExtension = transitionEnabled && hasNextScene
                ? transitionDuration
                : 0;
            var clipDuration = renderDuration + visualExtension;
            var clipPath = Path.Combine(workPath, $"scene-{scene.Order:000}.mp4");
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

            arguments.AddRange(["-i", visualPath]);
            var filter = BuildSceneVideoFilter(
                visual,
                subtitle,
                index + (hasShortsIntro ? 1 : 0),
                timelineClipCount,
                renderDuration,
                clipDuration,
                visualExtension,
                transitionEnabled,
                width,
                height);

            arguments.AddRange([
                "-t", Format(clipDuration),
                "-vf", filter,
                "-an",
                "-c:v", "libx264",
                "-preset", "veryfast",
                "-pix_fmt", "yuv420p",
                clipPath
            ]);
            await FfmpegProcess.RunAsync(
                _options.ExecutablePath,
                arguments,
                logger,
                cancellationToken);
            clips.Add(new RenderedSceneClip(clipPath, audioPath, renderDuration));
        }

        var finalName = storage.GetProjectFile(project.Id, "output", "final.mp4");
        var finalPath = storage.PrepareFile(finalName);
        await ComposeFinalVideoAsync(
            clips,
            transitionEnabled,
            transitionType,
            transitionDuration,
            finalPath,
            cancellationToken);
        return finalName;
    }

    private async Task<RenderedSceneClip> CreateShortsIntroClipAsync(
        string workPath,
        int width,
        int height,
        double visualExtension,
        CancellationToken cancellationToken)
    {
        var options = _options.ShortsIntro;
        ValidateShortsIntroOptions(options);
        var sourcePath = ResolveBundledAssetPath(
            options.FilePath,
            "A vinheta de Shorts");
        if (!File.Exists(sourcePath))
        {
            throw new InvalidOperationException(
                $"A vinheta de Shorts não foi encontrada: {sourcePath}");
        }

        var fontPath = ResolveFontPath(_thumbnailOptions.FontPath);
        var duration = options.DurationSeconds;
        var clipDuration = duration + visualExtension;
        var fadeInEnd =
            options.TextStartSeconds +
            options.TextFadeInSeconds;
        var fadeOutStart =
            duration -
            options.TextFadeOutSeconds;
        var alphaExpression =
            $"if(lt(t,{Format(options.TextStartSeconds)}),0," +
            $"if(lt(t,{Format(fadeInEnd)})," +
            $"(t-{Format(options.TextStartSeconds)})/" +
            $"{Format(options.TextFadeInSeconds)}," +
            $"if(lt(t,{Format(fadeOutStart)}),1," +
            $"if(lt(t,{Format(duration)})," +
            $"({Format(duration)}-t)/" +
            $"{Format(options.TextFadeOutSeconds)},0))))";
        var fontSize = Math.Clamp(
            (int)Math.Round(width * 92d / 720d),
            72,
            180);
        var borderWidth = Math.Clamp(
            (int)Math.Round(width / 144d),
            4,
            10);
        var shadowOffset = Math.Clamp(
            (int)Math.Round(width / 180d),
            3,
            8);
        var title = EscapeDrawText(
            string.Join(
                ' ',
                options.Text.Split(
                    [' ', '\r', '\n', '\t'],
                    StringSplitOptions.RemoveEmptyEntries |
                    StringSplitOptions.TrimEntries))
                .ToUpperInvariant());
        var videoFilter =
            $"scale={width}:{height}:force_original_aspect_ratio=decrease," +
            $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=0x07111f," +
            $"setsar=1,trim=duration={Format(duration)},setpts=PTS-STARTPTS," +
            $"drawtext=fontfile='{EscapeFilterPath(fontPath)}':" +
            $"text='{title}':" +
            $"fontcolor={ToFfmpegColor(_thumbnailOptions.TextColor, "FFFFFF")}:" +
            $"fontsize={fontSize}:borderw={borderWidth}:" +
            $"bordercolor={ToFfmpegColor(_thumbnailOptions.OutlineColor, "090A0F")}@0.92:" +
            $"shadowx={shadowOffset}:shadowy={shadowOffset}:" +
            "shadowcolor=black@0.65:" +
            "x=(w-text_w)/2:y=(h-text_h)/2:" +
            $"alpha='{alphaExpression}'," +
            $"tpad=stop_mode=clone:stop_duration={Format(visualExtension)}," +
            "fps=25";
        var audioFadeOutStart = Math.Max(0, duration - 0.2);
        var audioFilter =
            $"atrim=duration={Format(duration)},asetpts=PTS-STARTPTS," +
            $"volume={Format(options.AudioVolume)}," +
            $"afade=t=out:st={Format(audioFadeOutStart)}:d=0.2," +
            $"apad=pad_dur={Format(visualExtension)}," +
            $"atrim=duration={Format(clipDuration)}";
        var clipPath = Path.Combine(workPath, "shorts-intro.mp4");
        var arguments = new List<string>
        {
            "-y",
            "-i",
            sourcePath,
            "-map",
            "0:v:0",
            "-map",
            "0:a:0",
            "-vf",
            videoFilter,
            "-af",
            audioFilter,
            "-t",
            Format(clipDuration),
            "-c:v",
            "libx264",
            "-preset",
            "veryfast",
            "-pix_fmt",
            "yuv420p",
            "-c:a",
            "aac",
            "-b:a",
            "128k",
            clipPath
        };
        await FfmpegProcess.RunAsync(
            _options.ExecutablePath,
            arguments,
            logger,
            cancellationToken);
        logger.LogInformation(
            "Vinheta de Shorts adicionada com o título {Title}.",
            options.Text);
        return new RenderedSceneClip(
            clipPath,
            clipPath,
            duration);
    }

    private string BuildSceneVideoFilter(
        Asset visual,
        Asset? subtitle,
        int sceneIndex,
        int sceneCount,
        double renderDuration,
        double clipDuration,
        double visualExtension,
        bool transitionEnabled,
        int width,
        int height)
    {
        var filter =
            $"scale={width}:{height}:force_original_aspect_ratio=decrease," +
            $"pad={width}:{height}:(ow-iw)/2:(oh-ih)/2:color=0x0e1018," +
            "setsar=1";

        if (visual.Type == AssetType.Video)
        {
            filter +=
                $",tpad=stop_mode=clone:stop_duration={Format(1.5 + visualExtension)}" +
                ",fps=25";
        }
        else if (_options.ImageMotion.Enabled && _options.ImageMotion.ZoomPercent > 0)
        {
            filter += "," + BuildZoomFilter(
                sceneIndex,
                clipDuration,
                width,
                height);
        }
        else
        {
            filter += ",fps=25";
        }

        var fadeDuration = Math.Min(
            Math.Clamp(_options.Transition.DurationSeconds, 0.1, 2),
            Math.Max(0.1, renderDuration / 3));
        if (sceneIndex == 0 || !transitionEnabled)
        {
            filter += $",fade=t=in:st=0:d={Format(fadeDuration)}";
        }

        if (sceneIndex + 1 == sceneCount || !transitionEnabled)
        {
            var fadeOutStart = Math.Max(0, renderDuration - fadeDuration);
            filter +=
                $",fade=t=out:st={Format(fadeOutStart)}:d={Format(fadeDuration)}";
        }

        if (subtitle is not null)
        {
            filter +=
                $",subtitles=filename='{EscapeFilterPath(storage.GetAbsolutePath(subtitle.FilePath))}'" +
                ":force_style='FontName=Arial,FontSize=22,PrimaryColour=&H00FFFFFF," +
                "OutlineColour=&H70000000,BorderStyle=3,Outline=1,Shadow=0,MarginV=36'";
        }

        return filter;
    }

    private string BuildZoomFilter(
        int sceneIndex,
        double clipDuration,
        int width,
        int height)
    {
        var zoomPercent = Math.Clamp(_options.ImageMotion.ZoomPercent, 0, 20);
        var delta = zoomPercent / 100;
        var maximumZoom = 1 + delta;
        var frames = Math.Max(1, (int)Math.Ceiling(clipDuration * 25));
        var zoomExpression = sceneIndex % 2 == 0
            ? $"min(1+{Format(delta)}*on/{frames}\\,{Format(maximumZoom)})"
            : $"max({Format(maximumZoom)}-{Format(delta)}*on/{frames}\\,1)";

        return
            $"zoompan=z='{zoomExpression}':" +
            "x='iw/2-(iw/zoom/2)':y='ih/2-(ih/zoom/2)':" +
            $"d=1:s={width}x{height}:fps=25";
    }

    private async Task ComposeFinalVideoAsync(
        IReadOnlyList<RenderedSceneClip> clips,
        bool transitionEnabled,
        string transitionType,
        double transitionDuration,
        string finalPath,
        CancellationToken cancellationToken)
    {
        var arguments = new List<string> { "-y" };
        foreach (var clip in clips)
        {
            arguments.AddRange(["-i", clip.VideoPath]);
        }

        foreach (var clip in clips)
        {
            arguments.AddRange(["-i", clip.AudioPath]);
        }

        var customMusicInput = AddCustomMusicInput(arguments, clips.Count);
        var filters = new List<string>();
        for (var index = 0; index < clips.Count; index++)
        {
            filters.Add(
                $"[{index}:v]settb=AVTB,setpts=PTS-STARTPTS[vbase{index}]");
        }

        string videoOutput;
        if (transitionEnabled)
        {
            var currentVideo = "[vbase0]";
            var offset = clips[0].DurationSeconds;
            for (var index = 1; index < clips.Count; index++)
            {
                var output = $"[vtransition{index}]";
                filters.Add(
                    $"{currentVideo}[vbase{index}]xfade=transition={transitionType}:" +
                    $"duration={Format(transitionDuration)}:offset={Format(offset)}{output}");
                currentVideo = output;
                offset += clips[index].DurationSeconds;
            }

            videoOutput = currentVideo;
        }
        else if (clips.Count > 1)
        {
            var videoInputs = string.Concat(
                Enumerable.Range(0, clips.Count).Select(index => $"[vbase{index}]"));
            filters.Add($"{videoInputs}concat=n={clips.Count}:v=1:a=0[vout]");
            videoOutput = "[vout]";
        }
        else
        {
            filters.Add("[vbase0]null[vout]");
            videoOutput = "[vout]";
        }

        for (var index = 0; index < clips.Count; index++)
        {
            var audioInput = clips.Count + index;
            filters.Add(
                $"[{audioInput}:a]atrim=duration={Format(clips[index].DurationSeconds)}," +
                "asetpts=PTS-STARTPTS,aresample=44100," +
                "aformat=sample_fmts=fltp:sample_rates=44100:channel_layouts=stereo" +
                $"[audio{index}]");
        }

        string audioOutput;
        if (clips.Count > 1)
        {
            var audioInputs = string.Concat(
                Enumerable.Range(0, clips.Count).Select(index => $"[audio{index}]"));
            filters.Add($"{audioInputs}concat=n={clips.Count}:v=0:a=1[aout]");
            audioOutput = "[aout]";
        }
        else
        {
            audioOutput = "[audio0]";
        }

        audioOutput = AddBackgroundMusicFilters(
            filters,
            audioOutput,
            customMusicInput,
            clips.Sum(clip => clip.DurationSeconds));

        arguments.AddRange([
            "-filter_complex", string.Join(';', filters),
            "-map", videoOutput,
            "-map", audioOutput,
            "-c:v", "libx264",
            "-preset", "veryfast",
            "-pix_fmt", "yuv420p",
            "-c:a", "aac",
            "-b:a", "128k",
            "-shortest",
            "-movflags", "+faststart",
            finalPath
        ]);
        await FfmpegProcess.RunAsync(
            _options.ExecutablePath,
            arguments,
            logger,
            cancellationToken);
    }

    private int? AddCustomMusicInput(List<string> arguments, int clipCount)
    {
        if (!_options.BackgroundMusic.Enabled)
        {
            return null;
        }

        ValidateBackgroundMusicOptions();
        if (_options.BackgroundMusic.Source.Equals(
                "GeneratedAmbient",
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string? musicPath;
        if (_options.BackgroundMusic.Source.Equals(
                "File",
                StringComparison.OrdinalIgnoreCase))
        {
            musicPath = ResolveCustomMusicPath();
        }
        else if (_options.BackgroundMusic.Source.Equals(
                     "Playlist",
                     StringComparison.OrdinalIgnoreCase))
        {
            musicPath = SelectPlaylistMusicPath();
            if (musicPath is null)
            {
                return null;
            }
        }
        else
        {
            throw new InvalidOperationException(
                "Ffmpeg:BackgroundMusic:Source deve ser GeneratedAmbient, File ou Playlist.");
        }

        arguments.AddRange(["-stream_loop", "-1", "-i", musicPath]);
        return clipCount * 2;
    }

    private string ResolveCustomMusicPath()
    {
        if (string.IsNullOrWhiteSpace(_options.BackgroundMusic.FilePath))
        {
            throw new InvalidOperationException(
                "Configure Ffmpeg:BackgroundMusic:FilePath para usar uma música própria.");
        }

        var musicPath = storage.GetAbsolutePath(_options.BackgroundMusic.FilePath);
        if (!File.Exists(musicPath))
        {
            throw new InvalidOperationException(
                "O arquivo configurado como música de fundo não foi encontrado.");
        }

        return musicPath;
    }

    private string? SelectPlaylistMusicPath()
    {
        var availableTracks = new List<string>();
        foreach (var configuredTrack in _options.BackgroundMusic.Playlist)
        {
            if (string.IsNullOrWhiteSpace(configuredTrack))
            {
                continue;
            }

            var trackPath = ResolveBundledMusicPath(configuredTrack);
            if (File.Exists(trackPath))
            {
                availableTracks.Add(trackPath);
            }
            else
            {
                logger.LogWarning(
                    "Faixa da playlist não encontrada: {TrackPath}.",
                    configuredTrack);
            }
        }

        if (availableTracks.Count == 0)
        {
            logger.LogWarning(
                "Nenhuma faixa da playlist está disponível; usando a trilha ambiente gerada.");
            return null;
        }

        var selectedTrack = musicSelector.Select(availableTracks);
        logger.LogInformation(
            "Música de fundo selecionada: {TrackName}.",
            Path.GetFileName(selectedTrack));
        return selectedTrack;
    }

    private static string ResolveBundledMusicPath(string relativePath) =>
        ResolveBundledAssetPath(
            relativePath,
            "O caminho de uma faixa da playlist");

    private static string ResolveBundledAssetPath(
        string relativePath,
        string description)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            throw new InvalidOperationException(
                $"{description} não pode ficar vazio.");
        }

        if (Path.IsPathRooted(relativePath))
        {
            throw new InvalidOperationException(
                $"{description} deve ser relativo ao aplicativo.");
        }

        var applicationRoot = Path.GetFullPath(AppContext.BaseDirectory);
        var absolutePath = Path.GetFullPath(
            Path.Combine(applicationRoot, relativePath));
        var rootPrefix = applicationRoot.EndsWith(Path.DirectorySeparatorChar)
            ? applicationRoot
            : applicationRoot + Path.DirectorySeparatorChar;
        if (!absolutePath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{description} está fora do aplicativo.");
        }

        return absolutePath;
    }

    private static string ResolveFontPath(string configuredPath)
    {
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            throw new InvalidOperationException(
                "Configure Thumbnail:FontPath para renderizar a vinheta de Shorts.");
        }

        var fontPath = Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(AppContext.BaseDirectory, configuredPath);
        fontPath = Path.GetFullPath(fontPath);
        if (!File.Exists(fontPath))
        {
            throw new InvalidOperationException(
                $"A fonte configurada para a thumbnail e a vinheta não foi encontrada: {fontPath}");
        }

        return fontPath;
    }

    private string AddBackgroundMusicFilters(
        List<string> filters,
        string voiceOutput,
        int? customMusicInput,
        double totalDuration)
    {
        if (!_options.BackgroundMusic.Enabled)
        {
            return voiceOutput;
        }

        ValidateBackgroundMusicOptions();
        if (customMusicInput is not null)
        {
            filters.Add(
                $"[{customMusicInput}:a]atrim=duration={Format(totalDuration)}," +
                "asetpts=PTS-STARTPTS,aresample=44100," +
                "aformat=sample_fmts=fltp:sample_rates=44100:channel_layouts=stereo" +
                "[musicraw]");
        }
        else
        {
            const string leftChannel =
                "(0.72+0.18*sin(2*PI*0.08*t))*" +
                "(0.28*sin(2*PI*110*t)+0.16*sin(2*PI*164.81*t)+" +
                "0.10*sin(2*PI*220*t))";
            const string rightChannel =
                "(0.72+0.18*sin(2*PI*0.08*t+0.4))*" +
                "(0.28*sin(2*PI*110*t+0.15)+0.16*sin(2*PI*164.81*t+0.25)+" +
                "0.10*sin(2*PI*220*t+0.35))";
            filters.Add(
                $"aevalsrc=exprs='{leftChannel}|{rightChannel}':" +
                $"s=44100:d={Format(totalDuration)}:c=stereo[musicraw]");
        }

        var fadeDuration = Math.Min(2, Math.Max(0.25, totalDuration / 4));
        var fadeOutStart = Math.Max(0, totalDuration - fadeDuration);
        var generatedMusicEffects = customMusicInput is null
            ? "lowpass=f=900," +
              "aecho=in_gain=0.8:out_gain=0.5:delays=450|900:decays=0.16|0.08,"
            : "";
        filters.Add(
            $"[musicraw]{generatedMusicEffects}" +
            $"atrim=duration={Format(totalDuration)}," +
            $"volume={Format(_options.BackgroundMusic.Volume)}," +
            $"afade=t=in:st=0:d={Format(fadeDuration)}," +
            $"afade=t=out:st={Format(fadeOutStart)}:d={Format(fadeDuration)}" +
            "[musicbed]");

        if (_options.BackgroundMusic.DuckingEnabled)
        {
            filters.Add($"{voiceOutput}asplit=2[voice_main][voice_sidechain]");
            filters.Add(
                "[musicbed][voice_sidechain]sidechaincompress=" +
                "threshold=0.025:ratio=10:attack=15:release=500[duckedmusic]");
            filters.Add(
                "[voice_main][duckedmusic]amix=" +
                "inputs=2:duration=first:dropout_transition=0:normalize=0," +
                "alimiter=limit=0.95[finalaudio]");
        }
        else
        {
            filters.Add(
                $"{voiceOutput}[musicbed]amix=" +
                "inputs=2:duration=first:dropout_transition=0:normalize=0," +
                "alimiter=limit=0.95[finalaudio]");
        }

        return "[finalaudio]";
    }

    private void ValidateBackgroundMusicOptions()
    {
        if (_options.BackgroundMusic.Volume is < 0 or > 1)
        {
            throw new InvalidOperationException(
                "Ffmpeg:BackgroundMusic:Volume deve ficar entre 0 e 1.");
        }
    }

    private static void ValidateShortsIntroOptions(
        FfmpegShortsIntroOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.FilePath))
        {
            throw new InvalidOperationException(
                "Ffmpeg:ShortsIntro:FilePath não pode ficar vazio.");
        }

        if (string.IsNullOrWhiteSpace(options.Text))
        {
            throw new InvalidOperationException(
                "Ffmpeg:ShortsIntro:Text não pode ficar vazio.");
        }

        if (options.DurationSeconds is <= 0 or > 10)
        {
            throw new InvalidOperationException(
                "Ffmpeg:ShortsIntro:DurationSeconds deve ficar entre 0 e 10 segundos.");
        }

        if (options.TextStartSeconds < 0 ||
            options.TextFadeInSeconds <= 0 ||
            options.TextStartSeconds + options.TextFadeInSeconds >=
            options.DurationSeconds)
        {
            throw new InvalidOperationException(
                "O início e o fade-in do texto da vinheta precisam caber na duração configurada.");
        }

        if (options.TextFadeOutSeconds <= 0 ||
            options.TextFadeOutSeconds >= options.DurationSeconds)
        {
            throw new InvalidOperationException(
                "Ffmpeg:ShortsIntro:TextFadeOutSeconds deve ser positivo e menor que a duração.");
        }

        if (options.AudioVolume is < 0 or > 1)
        {
            throw new InvalidOperationException(
                "Ffmpeg:ShortsIntro:AudioVolume deve ficar entre 0 e 1.");
        }
    }

    private string ResolveTransitionType(bool transitionEnabled)
    {
        if (!transitionEnabled)
        {
            return "fade";
        }

        var transitionType = _options.Transition.Type.Trim();
        if (!AllowedTransitions.Contains(transitionType))
        {
            throw new InvalidOperationException(
                $"A transição FFmpeg '{transitionType}' não é suportada.");
        }

        return transitionType.ToLowerInvariant();
    }

    private double ResolveTransitionDuration(
        IReadOnlyList<Scene> scenes,
        bool transitionEnabled)
    {
        if (!transitionEnabled)
        {
            return 0;
        }

        if (_options.Transition.DurationSeconds <= 0 ||
            _options.Transition.DurationSeconds > 2)
        {
            throw new InvalidOperationException(
                "Ffmpeg:Transition:DurationSeconds deve ser maior que 0 e no máximo 2 segundos.");
        }

        var shortestScene = scenes.Min(
            scene => scene.AudioDurationSeconds ?? scene.DurationSeconds);
        return Math.Min(
            _options.Transition.DurationSeconds,
            Math.Max(0.1, shortestScene / 2));
    }

    private static string Format(double value) =>
        value.ToString("0.###", CultureInfo.InvariantCulture);

    private static string EscapeFilterPath(string path) =>
        path.Replace("\\", "/").Replace(":", "\\:").Replace("'", "\\'");

    private static string EscapeDrawText(string value) =>
        value
            .Replace("\\", "\\\\")
            .Replace(":", "\\:")
            .Replace("'", "\\'")
            .Replace("%", "\\%");

    private static string ToFfmpegColor(
        string configuredColor,
        string fallback)
    {
        var normalized = configuredColor.Trim().TrimStart('#');
        return normalized.Length == 6 &&
               normalized.All(Uri.IsHexDigit)
            ? $"0x{normalized.ToUpperInvariant()}"
            : $"0x{fallback}";
    }

    private sealed record RenderedSceneClip(
        string VideoPath,
        string AudioPath,
        double DurationSeconds);
}

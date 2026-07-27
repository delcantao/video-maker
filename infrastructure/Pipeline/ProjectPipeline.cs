using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure;

public sealed class ProjectPipeline(
    VideoMakerDbContext db,
    ICharacterService characters,
    ITextGenerationService textGeneration,
    ITextToSpeechService speech,
    IImageGenerationService images,
    IVideoGenerationService videos,
    IStockMediaService stockMedia,
    IVideoRenderer renderer,
    IThumbnailGenerationService thumbnails,
    IYouTubeService youTube,
    LocalFileStorage storage,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<SceneGenerationOptions> sceneGenerationOptions,
    IOptions<ThumbnailOptions> thumbnailOptions) : IProjectPipeline
{
    private static readonly JsonSerializerOptions SourceMetadataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly VideoProviderOptions _videoOptions = aiOptions.Value.Video;
    private readonly SceneGenerationOptions _sceneGenerationOptions =
        sceneGenerationOptions.Value;
    private readonly ThumbnailOptions _thumbnailOptions = thumbnailOptions.Value;

    public async Task ExecuteAsync(ProjectJob job, CancellationToken cancellationToken)
    {
        var project = await db.Projects
            .AsSplitQuery()
            .Include(x => x.Script)
            .Include(x => x.Scenes.OrderBy(scene => scene.Order))
                .ThenInclude(x => x.Assets)
            .SingleAsync(x => x.Id == job.ProjectId, cancellationToken);

        project.LastError = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await characters.EnsureProjectCharacterAsync(
            project,
            cancellationToken);

        switch (job.Type)
        {
            case JobType.GenerateDraft:
                project.Status = ProjectStatus.Generating;
                project.ProgressPercent = 5;
                await db.SaveChangesAsync(cancellationToken);
                await GenerateScriptAsync(project, job.Attempts, cancellationToken);
                await GenerateScenesAsync(project, job.Attempts, cancellationToken);
                await GenerateThumbnailAsync(
                    project,
                    ThumbnailFormat.YouTube,
                    job.Attempts,
                    cancellationToken);
                await GenerateAudioAsync(project, missingOnly: false, cancellationToken);
                await GenerateAssetsAsync(project, missingOnly: false, cancellationToken);
                project.Status = ProjectStatus.WaitingApproval;
                project.ProgressPercent = 90;
                break;
            case JobType.GenerateScript:
                await GenerateScriptAsync(project, job.Attempts, cancellationToken);
                await GenerateThumbnailAsync(
                    project,
                    ThumbnailFormat.YouTube,
                    job.Attempts,
                    cancellationToken);
                project.Status = ProjectStatus.Draft;
                break;
            case JobType.GenerateScenes:
                await GenerateScenesAsync(project, job.Attempts, cancellationToken);
                project.Status = ProjectStatus.Draft;
                break;
            case JobType.GenerateAudio:
                await GenerateAudioAsync(project, missingOnly: false, cancellationToken);
                project.Status = ProjectStatus.Draft;
                break;
            case JobType.GenerateAssets:
                await GenerateAssetsAsync(project, missingOnly: false, cancellationToken);
                project.Status = ProjectStatus.WaitingApproval;
                project.ProgressPercent = 90;
                break;
            case JobType.GenerateThumbnail:
                await GenerateThumbnailAsync(
                    project,
                    ThumbnailFormat.YouTube,
                    job.Attempts,
                    cancellationToken);
                project.Status = project.FinalVideoPath is not null
                    ? ProjectStatus.Completed
                    : project.Scenes.Count > 0
                        ? ProjectStatus.WaitingApproval
                        : ProjectStatus.Draft;
                break;
            case JobType.GenerateInstagramThumbnail:
                await GenerateThumbnailAsync(
                    project,
                    ThumbnailFormat.Instagram,
                    job.Attempts,
                    cancellationToken);
                project.Status = project.FinalVideoPath is not null
                    ? ProjectStatus.Completed
                    : project.Scenes.Count > 0
                        ? ProjectStatus.WaitingApproval
                        : ProjectStatus.Draft;
                break;
            case JobType.RegenerateSceneAudio:
                await RegenerateSceneAudioAsync(project, job.SceneId, cancellationToken);
                project.Status = ProjectStatus.WaitingApproval;
                break;
            case JobType.RegenerateScene:
            case JobType.RegenerateSceneVisual:
                await RegenerateSceneVisualAsync(project, job.SceneId, cancellationToken);
                project.Status = ProjectStatus.WaitingApproval;
                break;
            case JobType.Render:
                ValidateReadyToRender(project);
                project.Status = ProjectStatus.Rendering;
                project.ProgressPercent = Math.Max(project.ProgressPercent, 92);
                await db.SaveChangesAsync(cancellationToken);
                project.FinalVideoPath = await renderer.RenderAsync(
                    project,
                    project.Scenes,
                    cancellationToken);
                project.Status = ProjectStatus.Completed;
                project.ProgressPercent = 100;
                break;
            case JobType.UploadYouTube:
                await UploadToYouTubeAsync(project, cancellationToken);
                project.Status = ProjectStatus.Completed;
                project.ProgressPercent = 100;
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(job.Type),
                    job.Type,
                    "Tipo de job desconhecido.");
        }

        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task GenerateThumbnailAsync(
        VideoProject project,
        ThumbnailFormat format,
        int attempt,
        CancellationToken cancellationToken)
    {
        if (!_thumbnailOptions.Enabled)
        {
            return;
        }

        if (project.Script is null)
        {
            throw new InvalidOperationException(
                "Gere o roteiro antes de criar a thumbnail.");
        }

        var result = await thumbnails.GenerateAsync(
            new ThumbnailGenerationRequest
            {
                ProjectId = project.Id,
                Attempt = Math.Max(1, attempt),
                Format = format,
                OriginalQuestion = project.OriginalQuestion,
                VideoTitle = project.Script.Title,
                Script = project.Script.FullText,
                ScenePrompts = project.Scenes
                    .OrderBy(scene => scene.Order)
                    .Select(scene => scene.Prompt)
                    .Where(prompt => !string.IsNullOrWhiteSpace(prompt))
                    .ToArray()
            },
            cancellationToken);

        if (format == ThumbnailFormat.Instagram)
        {
            project.InstagramThumbnailPath = result.ThumbnailFilePath;
            project.InstagramThumbnailBackgroundPath = result.BackgroundFilePath;
            project.InstagramThumbnailQuestion = result.Question;
            project.InstagramThumbnailProvider = result.Provider;
            project.InstagramThumbnailModel = result.Model;
        }
        else
        {
            project.ThumbnailPath = result.ThumbnailFilePath;
            project.ThumbnailBackgroundPath = result.BackgroundFilePath;
            project.ThumbnailQuestion = result.Question;
            project.ThumbnailProvider = result.Provider;
            project.ThumbnailModel = result.Model;
        }
        project.ProgressPercent = Math.Max(project.ProgressPercent, 48);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task UploadToYouTubeAsync(
        VideoProject project,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(project.FinalVideoPath))
        {
            throw new InvalidOperationException(
                "Renderize o vídeo antes de enviá-lo ao YouTube.");
        }

        if (!youTube.IsConfigured)
        {
            throw new InvalidOperationException(
                "Configure o OAuth do YouTube antes de publicar.");
        }

        project.Status = ProjectStatus.Publishing;
        project.LastError = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        var result = await youTube.PublishAsync(
            new YouTubePublishRequest
            {
                ProjectId = project.Id,
                Title = project.Script?.Title ?? project.Title,
                Description = BuildYouTubeDescription(project),
                VideoFilePath = project.FinalVideoPath,
                ThumbnailFilePath = project.ThumbnailPath,
                ExistingVideoId = project.YouTubeVideoId
            },
            cancellationToken);
        project.YouTubeVideoId = result.VideoId;
        project.YouTubeUrl = result.VideoUrl;
        project.YouTubeUploadedAt = result.UploadedAt;
        project.YouTubeThumbnailUploaded = result.ThumbnailUploaded;
        project.YouTubeUploadWarning = result.Warning;
    }

    private static string BuildYouTubeDescription(VideoProject project)
    {
        var sections = new[]
        {
            $"Pergunta: {project.OriginalQuestion}",
            project.Script?.FullText,
            project.Kind == ProjectKind.YouTubeShort ? "#Shorts" : null
        };
        return string.Join(
            "\n\n",
            sections.Where(value => !string.IsNullOrWhiteSpace(value)));
    }

    private async Task GenerateScriptAsync(
        VideoProject project,
        int attempt,
        CancellationToken cancellationToken)
    {
        var generated = await textGeneration.GenerateScriptAsync(
            new ScriptGenerationRequest
            {
                ProjectId = project.Id,
                Attempt = Math.Max(1, attempt),
                OriginalQuestion = project.OriginalQuestion,
                Language = "pt-BR",
                DesiredDurationSeconds =
                    project.DesiredDurationSeconds ??
                    _sceneGenerationOptions.DesiredProjectDurationSeconds,
                TargetAudience = "público geral",
                Style = project.Kind == ProjectKind.YouTubeShort
                    ? "educativo, enérgico, conciso e direto"
                    : "educativo, claro e direto",
                Notes = project.GenerationNotes,
                CharacterSystemPrompt = project.CharacterSystemPrompt,
                Model = project.TextModel
            },
            cancellationToken);

        if (project.Script is null)
        {
            var script = new Script { ProjectId = project.Id };
            db.Scripts.Add(script);
            project.Script = script;
        }

        project.Script.Title = generated.Title;
        project.Script.Hook = generated.Hook;
        project.Script.FullText = generated.FullNarration;
        project.Script.Conclusion = generated.Conclusion;
        project.Script.Provider = generated.Provider;
        project.Script.Model = generated.Model;
        if (!string.IsNullOrWhiteSpace(generated.Title))
        {
            project.Title = generated.Title[..Math.Min(generated.Title.Length, 160)];
        }

        project.ProgressPercent = Math.Max(project.ProgressPercent, 22);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task GenerateScenesAsync(
        VideoProject project,
        int attempt,
        CancellationToken cancellationToken)
    {
        if (project.Script is null)
        {
            throw new InvalidOperationException("Gere o roteiro antes de criar as cenas.");
        }

        var drafts = await textGeneration.GenerateScenesAsync(
            new SceneGenerationRequest
            {
                ProjectId = project.Id,
                Attempt = Math.Max(1, attempt),
                OriginalQuestion = project.OriginalQuestion,
                Script = project.Script.FullText,
                DesiredDurationSeconds =
                    project.DesiredDurationSeconds ??
                    _sceneGenerationOptions.DesiredProjectDurationSeconds,
                TargetSceneCount = project.TargetSceneCount ??
                    _sceneGenerationOptions.TargetSceneCount,
                MinSceneDurationSeconds =
                    project.MinSceneDurationSeconds ??
                    _sceneGenerationOptions.MinSceneDurationSeconds,
                MaxSceneDurationSeconds =
                    project.MaxSceneDurationSeconds ??
                    _sceneGenerationOptions.MaxSceneDurationSeconds,
                VideoFormat = ProjectAspectRatio(project),
                Model = project.TextModel
            },
            cancellationToken);

        foreach (var scene in project.Scenes)
        {
            DeleteFiles(scene.Assets.Select(x => x.FilePath));
            storage.Delete(scene.AlignmentFilePath);
            storage.Delete(storage.GetSceneFile(
                project.Id,
                scene.Id,
                "source.json"));
        }

        db.Scenes.RemoveRange(project.Scenes);
        project.Scenes.Clear();
        for (var index = 0; index < drafts.Count; index++)
        {
            var draft = drafts[index];
            var scene = new Scene
            {
                ProjectId = project.Id,
                Order = index + 1,
                Narration = draft.Narration,
                DurationSeconds = Math.Clamp(
                    draft.SuggestedVideoDurationSeconds,
                    project.MinSceneDurationSeconds ??
                    _sceneGenerationOptions.MinSceneDurationSeconds,
                    project.MaxSceneDurationSeconds ??
                    _sceneGenerationOptions.MaxSceneDurationSeconds),
                VisualType = ParseVisualType(draft.VisualType),
                Prompt = draft.VisualPrompt,
                Caption = draft.Caption,
                Status = SceneStatus.ScriptReady
            };
            db.Scenes.Add(scene);
            project.Scenes.Add(scene);
        }

        project.ProgressPercent = Math.Max(project.ProgressPercent, 42);
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task GenerateAudioAsync(
        VideoProject project,
        bool missingOnly,
        CancellationToken cancellationToken)
    {
        if (project.Scenes.Count == 0)
        {
            throw new InvalidOperationException("Gere as cenas antes da narração.");
        }

        var orderedScenes = project.Scenes.OrderBy(x => x.Order).ToArray();
        for (var index = 0; index < orderedScenes.Length; index++)
        {
            var scene = orderedScenes[index];
            var hasAudio = scene.Assets.Any(x => x.Type == AssetType.Audio);
            var hasSubtitle = scene.Assets.Any(x => x.Type == AssetType.Subtitle);
            if (missingOnly && hasAudio && hasSubtitle)
            {
                continue;
            }

            await GenerateSceneAudioAsync(
                project,
                scene,
                index > 0 ? orderedScenes[index - 1].Narration : null,
                index + 1 < orderedScenes.Length ? orderedScenes[index + 1].Narration : null,
                cancellationToken);
        }

        project.ProgressPercent = Math.Max(project.ProgressPercent, 64);
    }

    private async Task GenerateSceneAudioAsync(
        VideoProject project,
        Scene scene,
        string? previousText,
        string? nextText,
        CancellationToken cancellationToken)
    {
        var current = scene.Assets
            .Where(x => x.Type is AssetType.Audio or AssetType.Subtitle)
            .ToArray();
        scene.Status = SceneStatus.AudioGenerating;
        scene.StartedAt = DateTimeOffset.UtcNow;
        scene.CompletedAt = null;
        scene.AttemptCount++;
        scene.ErrorMessage = null;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            var result = await speech.GenerateAsync(
                new SpeechGenerationRequest
                {
                    ProjectId = project.Id,
                    SceneId = scene.Id,
                    Attempt = scene.AttemptCount,
                    Text = scene.Narration,
                    PreviousText = previousText,
                    NextText = nextText,
                    TargetDurationSeconds = scene.DurationSeconds,
                    VoiceProvider = project.VoiceProvider,
                    VoiceId = project.VoiceId,
                    Model = project.SpeechModel
                },
                cancellationToken);
            var subtitlePath = storage.GetSceneFile(
                project.Id,
                scene.Id,
                "subtitle.srt");
            await WriteSubtitleAsync(
                subtitlePath,
                result.Alignment,
                scene.Narration,
                result.DurationSeconds,
                cancellationToken);

            var retainedPaths = new HashSet<string>(
                [result.AudioFilePath, subtitlePath, result.AlignmentFilePath ?? ""],
                StringComparer.OrdinalIgnoreCase);
            db.Assets.RemoveRange(current);
            DeleteFiles(
                current.Select(x => x.FilePath).Append(scene.AlignmentFilePath ?? ""),
                retainedPaths);
            scene.Assets.RemoveAll(x => current.Contains(x));

            var audioAsset = new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Audio,
                FilePath = result.AudioFilePath,
                Provider = result.Provider,
                Model = result.Model,
                DurationSeconds = result.DurationSeconds
            };
            var subtitleAsset = new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Subtitle,
                FilePath = subtitlePath,
                Provider = "System",
                Model = "srt"
            };
            db.Assets.AddRange(audioAsset, subtitleAsset);
            scene.Assets.Add(audioAsset);
            scene.Assets.Add(subtitleAsset);
            scene.AudioDurationSeconds = result.DurationSeconds;
            scene.DurationSeconds = result.DurationSeconds;
            scene.AlignmentFilePath = result.AlignmentFilePath;
            scene.CompletedAt = DateTimeOffset.UtcNow;
            scene.Status = ResolveReadyStatus(scene, hasVisual: HasVisual(scene));
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await MarkSceneFailedAsync(scene, exception, cancellationToken);
            throw;
        }
    }

    private async Task GenerateAssetsAsync(
        VideoProject project,
        bool missingOnly,
        CancellationToken cancellationToken)
    {
        if (project.Scenes.Count == 0)
        {
            throw new InvalidOperationException("Gere as cenas antes das mídias.");
        }

        foreach (var scene in project.Scenes.OrderBy(x => x.Order))
        {
            if (missingOnly && HasVisual(scene))
            {
                continue;
            }

            await GenerateSceneVisualAsync(project, scene, cancellationToken);
        }

        project.ProgressPercent = Math.Max(project.ProgressPercent, 88);
    }

    private async Task GenerateSceneVisualAsync(
        VideoProject project,
        Scene scene,
        CancellationToken cancellationToken)
    {
        var current = scene.Assets
            .Where(x => x.Type is AssetType.Image or AssetType.Video)
            .ToArray();
        scene.Status = SceneStatus.VisualGenerating;
        scene.StartedAt = DateTimeOffset.UtcNow;
        scene.CompletedAt = null;
        scene.AttemptCount++;
        scene.ErrorMessage = null;
        await db.SaveChangesAsync(cancellationToken);

        try
        {
            Asset asset;
            if (scene.VisualType == VisualType.AiVideo)
            {
                var result = await videos.GenerateAsync(
                    new VideoGenerationRequest
                    {
                        ProjectId = project.Id,
                        SceneId = scene.Id,
                        Attempt = scene.AttemptCount,
                        Prompt = scene.Prompt,
                        DurationSeconds = (int)Math.Ceiling(scene.DurationSeconds),
                        AspectRatio = ProjectAspectRatio(project),
                        Resolution = _videoOptions.Resolution,
                        Model = project.VideoModel
                    },
                    cancellationToken);
                asset = new Asset
                {
                    SceneId = scene.Id,
                    Type = AssetType.Video,
                    FilePath = result.VideoFilePath,
                    Provider = result.Provider,
                    Model = result.Model,
                    ExternalJobId = result.ExternalJobId,
                    DurationSeconds = result.DurationSeconds,
                    SourceMetadataJson = SerializeSource(result.SourceAsset)
                };
                scene.VideoDurationSeconds = result.DurationSeconds;
                scene.ExternalJobId = result.ExternalJobId;
            }
            else if (scene.VisualType == VisualType.StockVideo)
            {
                var result = await stockMedia.FindMediaAsync(
                    new StockMediaSearchRequest
                    {
                        Query = scene.Prompt,
                        PreferredType = StockMediaType.Video,
                        AllowVideos = true,
                        AllowImages = true,
                        Orientation = ProjectAspectRatio(project),
                        MaxResults = 10,
                        ProjectId = project.Id,
                        SceneId = scene.Id,
                        TargetDurationSeconds = scene.AudioDurationSeconds
                            ?? scene.DurationSeconds
                    },
                    cancellationToken);
                if (result?.LocalPath is not null)
                {
                    var duration = result.Duration?.TotalSeconds;
                    asset = new Asset
                    {
                        SceneId = scene.Id,
                        Type = result.MediaType == StockMediaType.Video
                            ? AssetType.Video
                            : AssetType.Image,
                        FilePath = result.LocalPath,
                        Provider = result.Provider,
                        Model = $"stock-{result.MediaType.ToString().ToLowerInvariant()}",
                        ExternalJobId = result.ProviderAssetId,
                        DurationSeconds = duration,
                        SourceMetadataJson = JsonSerializer.Serialize(
                            result,
                            SourceMetadataJsonOptions)
                    };
                    scene.VideoDurationSeconds =
                        result.MediaType == StockMediaType.Video
                            ? duration
                            : null;
                    scene.ExternalJobId = result.ProviderAssetId;
                }
                else
                {
                    throw new ProviderException(
                        "Nenhuma mídia de banco foi encontrada para esta cena.",
                        isTransient: true);
                }
            }
            else if (scene.VisualType == VisualType.AiImage)
            {
                asset = await CreateConfiguredImageAssetAsync(
                    project,
                    scene,
                    cancellationToken);
            }
            else
            {
                asset = await CreateConfiguredImageAssetAsync(
                    project,
                    scene,
                    cancellationToken);
            }

            if (asset.SourceMetadataJson is null)
            {
                storage.Delete(storage.GetSceneFile(
                    project.Id,
                    scene.Id,
                    "source.json"));
            }

            db.Assets.RemoveRange(current);
            DeleteFiles(
                current.Select(x => x.FilePath),
                new HashSet<string>([asset.FilePath], StringComparer.OrdinalIgnoreCase));
            scene.Assets.RemoveAll(x => current.Contains(x));
            db.Assets.Add(asset);
            scene.Assets.Add(asset);
            scene.CompletedAt = DateTimeOffset.UtcNow;
            scene.Status = ResolveReadyStatus(
                scene,
                hasVisual: true);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            await MarkSceneFailedAsync(scene, exception, cancellationToken);
            throw;
        }
    }

    private async Task<Asset> CreateConfiguredImageAssetAsync(
        VideoProject project,
        Scene scene,
        CancellationToken cancellationToken)
    {
        var result = await images.GenerateAsync(
            new ImageGenerationRequest
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Prompt = scene.Prompt,
                AspectRatio = ProjectAspectRatio(project)
            },
            cancellationToken);
        scene.VideoDurationSeconds = null;
        scene.ExternalJobId = result.ExternalJobId;
        return new Asset
        {
            SceneId = scene.Id,
            Type = AssetType.Image,
            FilePath = result.ImageFilePath,
            Provider = result.Provider,
            Model = result.Model,
            ExternalJobId = result.ExternalJobId,
            SourceMetadataJson = SerializeSource(result.SourceAsset)
        };
    }

    private static string? SerializeSource(StockMediaAsset? source) =>
        source is null
            ? null
            : JsonSerializer.Serialize(source, SourceMetadataJsonOptions);

    private string ProjectAspectRatio(VideoProject project) =>
        string.IsNullOrWhiteSpace(project.AspectRatio)
            ? _videoOptions.AspectRatio
            : project.AspectRatio;

    private async Task RegenerateSceneAudioAsync(
        VideoProject project,
        Guid? sceneId,
        CancellationToken cancellationToken)
    {
        var orderedScenes = project.Scenes.OrderBy(x => x.Order).ToArray();
        var index = Array.FindIndex(orderedScenes, x => x.Id == sceneId);
        if (index < 0)
        {
            throw new InvalidOperationException("Cena não encontrada.");
        }

        await GenerateSceneAudioAsync(
            project,
            orderedScenes[index],
            index > 0 ? orderedScenes[index - 1].Narration : null,
            index + 1 < orderedScenes.Length ? orderedScenes[index + 1].Narration : null,
            cancellationToken);
    }

    private async Task RegenerateSceneVisualAsync(
        VideoProject project,
        Guid? sceneId,
        CancellationToken cancellationToken)
    {
        var scene = project.Scenes.SingleOrDefault(x => x.Id == sceneId)
            ?? throw new InvalidOperationException("Cena não encontrada.");
        await GenerateSceneVisualAsync(project, scene, cancellationToken);
    }

    private static void ValidateReadyToRender(VideoProject project)
    {
        var issue = RenderReadiness.FindIssue(project.Scenes);
        if (issue is not null)
        {
            throw new InvalidOperationException(issue);
        }
    }

    private static SceneStatus ResolveReadyStatus(Scene scene, bool hasVisual)
    {
        if (RenderReadiness.NeedsDurationReview(scene))
        {
            scene.ErrorMessage = RenderReadiness.DurationReviewMessage(scene);
            return SceneStatus.NeedsReview;
        }

        scene.ErrorMessage = null;
        return hasVisual ? SceneStatus.VisualReady : SceneStatus.AudioReady;
    }

    private async Task MarkSceneFailedAsync(
        Scene scene,
        Exception exception,
        CancellationToken cancellationToken)
    {
        scene.Status = SceneStatus.Failed;
        scene.ErrorMessage = UserMessage(exception);
        scene.CompletedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task WriteSubtitleAsync(
        string relativePath,
        IReadOnlyList<SpeechAlignmentItem> alignment,
        string fallbackText,
        double durationSeconds,
        CancellationToken cancellationToken)
    {
        var entries = alignment.Count > 0
            ? alignment.Chunk(5).Select((group, index) => new
            {
                Index = index + 1,
                Start = group.First().StartSeconds,
                End = group.Last().EndSeconds,
                Text = string.Join(' ', group.Select(x => x.Text))
            })
            : [new { Index = 1, Start = 0d, End = durationSeconds, Text = fallbackText }];

        var lines = new List<string>();
        foreach (var entry in entries)
        {
            lines.Add(entry.Index.ToString(CultureInfo.InvariantCulture));
            lines.Add($"{FormatSrt(entry.Start)} --> {FormatSrt(entry.End)}");
            lines.Add(entry.Text);
            lines.Add("");
        }

        await File.WriteAllLinesAsync(
            storage.PrepareFile(relativePath),
            lines,
            cancellationToken);
    }

    private static string FormatSrt(double seconds)
    {
        var value = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{(int)value.TotalHours:00}:{value.Minutes:00}:{value.Seconds:00},{value.Milliseconds:000}");
    }

    private void DeleteFiles(
        IEnumerable<string> paths,
        ISet<string>? retainedPaths = null)
    {
        foreach (var path in paths.Where(x => !string.IsNullOrWhiteSpace(x)))
        {
            if (retainedPaths?.Contains(path) == true)
            {
                continue;
            }

            storage.Delete(path);
        }
    }

    private static bool HasVisual(Scene scene) =>
        scene.Assets.Any(x => x.Type is AssetType.Image or AssetType.Video);

    private static VisualType ParseVisualType(string value) =>
        value.Trim().ToLowerInvariant() switch
        {
            "ai_video" => VisualType.AiVideo,
            "diagram" => VisualType.Diagram,
            "stock_video" => VisualType.StockVideo,
            "title" => VisualType.Title,
            _ => VisualType.AiImage
        };

    private static string UserMessage(Exception exception) =>
        exception is ProviderException providerException
            ? providerException.UserMessage
            : exception.Message.Length <= 1_000
                ? exception.Message
                : exception.Message[..1_000];
}

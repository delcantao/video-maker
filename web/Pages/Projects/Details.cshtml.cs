using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text.Json.Serialization;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.Projects;

public sealed class DetailsModel(
    VideoMakerDbContext db,
    ProviderDiagnostics providerDiagnostics,
    IYouTubeService youTube,
    IVideoApiUsageTracker usageTracker) : PageModel
{
    private static readonly JsonSerializerOptions SourceJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public ProjectWorkspaceViewModel Workspace { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken cancellationToken)
    {
        var model = await LoadAsync(id, cancellationToken);
        if (model is null)
        {
            return NotFound();
        }

        Workspace = model;
        return Page();
    }

    public async Task<IActionResult> OnGetWorkspaceAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var model = await LoadAsync(id, cancellationToken);
        return model is null
            ? NotFound()
            : Partial("_ProjectWorkspace", model);
    }

    private async Task<ProjectWorkspaceViewModel?> LoadAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Script)
            .Include(x => x.Scenes.OrderBy(scene => scene.Order))
                .ThenInclude(x => x.Assets)
            .Include(x => x.Jobs)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (project is null)
        {
            return null;
        }

        var activeJobs = project.Jobs
            .Where(job => job.Status is JobStatus.Pending or JobStatus.Running)
            .OrderBy(job => job.CreatedAt)
            .ToArray();
        var isBusy = activeJobs.Length > 0;
        var scenes = project.Scenes.Select(scene =>
        {
            var visual = scene.Assets
                .Where(x => x.Type is AssetType.Image or AssetType.Video)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault();
            var audio = scene.Assets
                .Where(x => x.Type == AssetType.Audio)
                .OrderByDescending(x => x.CreatedAt)
                .FirstOrDefault();
            var source = ReadSourceMetadata(visual?.SourceMetadataJson);
            return new SceneViewModel(
                scene.Id,
                scene.Order,
                scene.Narration,
                scene.DurationSeconds,
                scene.VisualType,
                scene.Prompt,
                scene.Caption,
                scene.Status,
                visual?.FilePath,
                visual?.Type,
                audio?.FilePath,
                scene.AudioDurationSeconds,
                scene.VideoDurationSeconds,
                audio?.Provider,
                audio?.Model,
                visual?.Provider,
                visual?.Model,
                source?.SourceUrl,
                source?.AuthorName,
                source?.AuthorUrl,
                source?.LicenseName,
                source?.LicenseUrl,
                scene.ErrorMessage,
                scene.AttemptCount);
        }).ToArray();
        var renderBlockReason = isBusy
            ? ActiveJobsMessage(activeJobs)
            : RenderReadiness.FindIssue(
                project.Scenes,
                project.BurnSubtitles);
        var canRender = renderBlockReason is null;
        var youTubeConnected = await youTube.IsConnectedAsync(
            cancellationToken);
        var youTubeAccount = youTubeConnected
            ? await youTube.GetConnectedAccountAsync(cancellationToken)
            : null;
        var youTubeRetry = YouTubeUploadRetryState.From(project);
        var canUploadToYouTube =
            youTube.IsConfigured &&
            youTubeConnected &&
            !isBusy &&
            !string.IsNullOrWhiteSpace(project.FinalVideoPath) &&
            (string.IsNullOrWhiteSpace(project.YouTubeVideoId) ||
             !project.YouTubeThumbnailUploaded);
        var costs = await usageTracker.GetVideoSummaryAsync(
            project.Id,
            cancellationToken);

        return new ProjectWorkspaceViewModel(
            project.Id,
            project.Title,
            project.OriginalQuestion,
            project.CharacterName ?? "Personagem padrão",
            project.Kind,
            project.DesiredDurationSeconds,
            project.TargetSceneCount,
            project.MinSceneDurationSeconds,
            project.MaxSceneDurationSeconds,
            ResolveTextProviderLabel(project, providerDiagnostics),
            ResolveVisualStrategyLabel(project, providerDiagnostics),
            project.Status,
            project.ProgressPercent,
            project.UpdatedAt,
            project.LastError,
            project.FinalVideoPath,
            project.BurnSubtitles,
            project.ThumbnailPath,
            project.ThumbnailQuestion,
            project.ThumbnailProvider,
            project.ThumbnailModel,
            project.InstagramThumbnailPath,
            project.InstagramThumbnailQuestion,
            project.InstagramThumbnailProvider,
            project.InstagramThumbnailModel,
            youTube.IsConfigured,
            youTubeConnected,
            youTubeAccount,
            project.YouTubeUrl,
            project.YouTubeThumbnailUploaded,
            project.YouTubeUploadWarning,
            youTubeRetry.IsRetryable,
            youTubeRetry.Error,
            canUploadToYouTube,
            project.Script?.FullText,
            providerDiagnostics,
            costs,
            scenes,
            isBusy,
            canRender,
            renderBlockReason);
    }

    private static string ResolveTextProviderLabel(
        VideoProject project,
        ProviderDiagnostics providers) =>
        project.Script is null ||
        string.IsNullOrWhiteSpace(project.Script.Provider)
            ? project.Kind == ProjectKind.LongForm &&
              !string.IsNullOrWhiteSpace(project.TextModel)
                ? $"OpenAI / {project.TextModel}"
                : providers.Text
            : $"{project.Script.Provider} / {project.Script.Model}";

    private static string ResolveVisualStrategyLabel(
        VideoProject project,
        ProviderDiagnostics providers) =>
        project.Kind == ProjectKind.LongForm
            ? $"StockMedia prioritário · {providers.Video}"
            : providers.Video;

    private static StockMediaAsset? ReadSourceMetadata(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<StockMediaAsset>(
                json,
                SourceJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string ActiveJobsMessage(IReadOnlyCollection<ProjectJob> jobs)
    {
        if (jobs.Count == 1)
        {
            var job = jobs.Single();
            var state = job.Status == JobStatus.Running
                ? "está em processamento"
                : "está aguardando o worker";
            return $"A tarefa “{JobLabel(job.Type)}” {state}.";
        }

        return $"Há {jobs.Count} tarefas aguardando ou em processamento.";
    }

    private static string JobLabel(JobType type) => type switch
    {
        JobType.GenerateDraft => "gerar todo o projeto",
        JobType.GenerateScript => "gerar roteiro",
        JobType.GenerateScenes => "gerar cenas",
        JobType.GenerateAudio => "gerar áudios",
        JobType.GenerateAssets => "gerar visuais",
        JobType.GenerateThumbnail => "gerar thumbnail",
        JobType.GenerateInstagramThumbnail => "gerar capa do Instagram",
        JobType.Render => "renderizar vídeo",
        JobType.UploadYouTube => "enviar ao YouTube",
        JobType.RegenerateSceneAudio => "regenerar áudio",
        JobType.RegenerateSceneVisual => "regenerar visual",
        _ => "regenerar cena"
    };
}

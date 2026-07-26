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
    ProviderDiagnostics providerDiagnostics) : PageModel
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
            : RenderReadiness.FindIssue(project.Scenes);
        var canRender = renderBlockReason is null;

        return new ProjectWorkspaceViewModel(
            project.Id,
            project.Title,
            project.OriginalQuestion,
            project.Status,
            project.ProgressPercent,
            project.UpdatedAt,
            project.LastError,
            project.FinalVideoPath,
            project.ThumbnailPath,
            project.ThumbnailQuestion,
            project.ThumbnailProvider,
            project.ThumbnailModel,
            project.Script?.FullText,
            providerDiagnostics,
            scenes,
            isBusy,
            canRender,
            renderBlockReason);
    }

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
        JobType.Render => "renderizar vídeo",
        JobType.RegenerateSceneAudio => "regenerar áudio",
        JobType.RegenerateSceneVisual => "regenerar visual",
        _ => "regenerar cena"
    };
}

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure;

public sealed class AbandonedJobRecoveryService(
    VideoMakerDbContext db,
    IOptions<WorkerOptions> options,
    ILogger<AbandonedJobRecoveryService> logger)
{
    private readonly TimeSpan _timeout = TimeSpan.FromMinutes(
        Math.Max(1, options.Value.AbandonedJobTimeoutMinutes));

    public async Task<int> RecoverAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var cutoff = now.Subtract(_timeout);
        var abandonedJobs = await db.Jobs
            .Where(job =>
                job.Status == JobStatus.Running &&
                job.StartedAt != null &&
                job.StartedAt <= cutoff)
            .ToArrayAsync(cancellationToken);
        if (abandonedJobs.Length == 0)
        {
            return 0;
        }

        var projectIds = abandonedJobs
            .Select(job => job.ProjectId)
            .Distinct()
            .ToArray();
        var affectedSceneIds = abandonedJobs
            .Where(job => job.SceneId is not null)
            .Select(job => job.SceneId!.Value)
            .ToHashSet();

        foreach (var job in abandonedJobs)
        {
            job.Status = JobStatus.Failed;
            job.CompletedAt = now;
            job.AvailableAt = null;
            job.Error =
                "A tarefa foi interrompida porque o worker foi reiniciado ou deixou de responder.";
        }

        var projects = await db.Projects
            .AsSplitQuery()
            .Include(project => project.Jobs)
            .Include(project => project.Scenes)
                .ThenInclude(scene => scene.Assets)
            .Where(project => projectIds.Contains(project.Id))
            .ToArrayAsync(cancellationToken);

        foreach (var project in projects)
        {
            foreach (var scene in project.Scenes.Where(
                         scene =>
                             affectedSceneIds.Contains(scene.Id) ||
                             scene.Status is SceneStatus.AudioGenerating
                                 or SceneStatus.VisualGenerating))
            {
                RestoreSceneStatus(scene, project.BurnSubtitles, now);
            }

            if (project.Jobs.Any(
                    job => job.Status is JobStatus.Pending or JobStatus.Running))
            {
                continue;
            }

            var issue = RenderReadiness.FindIssue(
                project.Scenes,
                project.BurnSubtitles);
            if (project.Status is ProjectStatus.Generating or ProjectStatus.Rendering)
            {
                if (issue is null)
                {
                    project.Status = ProjectStatus.WaitingApproval;
                    project.ProgressPercent = 90;
                    project.LastError =
                        "Uma tarefa interrompida foi liberada automaticamente. " +
                        "Revise as cenas antes de renderizar.";
                }
                else
                {
                    project.Status = ProjectStatus.Error;
                    project.LastError =
                        "Uma tarefa foi interrompida e precisa ser executada novamente. " +
                        issue;
                }

                project.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogWarning(
            "{JobCount} jobs abandonados de {ProjectCount} projetos foram liberados.",
            abandonedJobs.Length,
            projectIds.Length);
        return abandonedJobs.Length;
    }

    private static void RestoreSceneStatus(
        Scene scene,
        bool requireSubtitles,
        DateTimeOffset now)
    {
        var hasAudio = scene.Assets.Any(asset => asset.Type == AssetType.Audio);
        var hasSubtitle = scene.Assets.Any(asset => asset.Type == AssetType.Subtitle);
        var hasVisual = scene.Assets.Any(
            asset => asset.Type is AssetType.Image or AssetType.Video);

        if (!hasAudio || (requireSubtitles && !hasSubtitle))
        {
            scene.Status = SceneStatus.Failed;
            scene.ErrorMessage =
                "A geração de áudio foi interrompida. Gere novamente a narração.";
        }
        else if (hasVisual &&
                 scene.AudioDurationSeconds is not null &&
                 scene.VideoDurationSeconds is not null &&
                 scene.AudioDurationSeconds.Value -
                 scene.VideoDurationSeconds.Value > 1.5)
        {
            scene.Status = SceneStatus.NeedsReview;
            scene.ErrorMessage =
                "A narração ficou maior do que a duração máxima da cena. Revise o texto.";
        }
        else
        {
            scene.Status = hasVisual
                ? SceneStatus.VisualReady
                : SceneStatus.AudioReady;
            scene.ErrorMessage = null;
        }

        scene.CompletedAt = now;
    }
}

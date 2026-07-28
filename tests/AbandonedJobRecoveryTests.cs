using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Tests;

public sealed class AbandonedJobRecoveryTests
{
    [Fact]
    public async Task RecoversOldRunningJobAndRestoresReadyScene()
    {
        await using var db = CreateDatabase();
        var project = CreateReadyProject(
            ProjectStatus.Rendering,
            SceneStatus.VisualGenerating);
        var job = new ProjectJob
        {
            ProjectId = project.Id,
            SceneId = project.Scenes[0].Id,
            Type = JobType.RegenerateSceneVisual,
            Status = JobStatus.Running,
            StartedAt = DateTimeOffset.UtcNow.AddHours(-2)
        };
        project.Jobs.Add(job);
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var recovered = await CreateService(db).RecoverAsync(CancellationToken.None);

        Assert.Equal(1, recovered);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.NotNull(job.CompletedAt);
        Assert.Contains("interrompida", job.Error);
        Assert.Equal(ProjectStatus.WaitingApproval, project.Status);
        Assert.Equal(90, project.ProgressPercent);
        Assert.Equal(SceneStatus.VisualReady, project.Scenes[0].Status);
        Assert.NotNull(project.LastError);
    }

    [Fact]
    public async Task DoesNotRecoverFreshRunningJob()
    {
        await using var db = CreateDatabase();
        var project = CreateReadyProject(
            ProjectStatus.Generating,
            SceneStatus.AudioGenerating);
        var job = new ProjectJob
        {
            ProjectId = project.Id,
            SceneId = project.Scenes[0].Id,
            Type = JobType.RegenerateSceneAudio,
            Status = JobStatus.Running,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-5)
        };
        project.Jobs.Add(job);
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var recovered = await CreateService(db).RecoverAsync(CancellationToken.None);

        Assert.Equal(0, recovered);
        Assert.Equal(JobStatus.Running, job.Status);
        Assert.Equal(ProjectStatus.Generating, project.Status);
        Assert.Equal(SceneStatus.AudioGenerating, project.Scenes[0].Status);
    }

    [Fact]
    public async Task SupersededAbandonedJobDoesNotDamageReadyProject()
    {
        await using var db = CreateDatabase();
        var project = CreateReadyProject(
            ProjectStatus.WaitingApproval,
            SceneStatus.VisualReady);
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.RegenerateSceneAudio,
            Status = JobStatus.Running,
            StartedAt = DateTimeOffset.UtcNow.AddHours(-2)
        });
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.GenerateDraft,
            Status = JobStatus.Completed,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-20),
            CompletedAt = DateTimeOffset.UtcNow.AddMinutes(-18)
        });
        db.Projects.Add(project);
        await db.SaveChangesAsync();

        var recovered = await CreateService(db).RecoverAsync(CancellationToken.None);

        Assert.Equal(1, recovered);
        Assert.Equal(ProjectStatus.WaitingApproval, project.Status);
        Assert.Null(project.LastError);
        Assert.Equal(SceneStatus.VisualReady, project.Scenes[0].Status);
    }

    [Fact]
    public void RenderReadinessExplainsMissingSubtitle()
    {
        var project = CreateReadyProject(
            ProjectStatus.WaitingApproval,
            SceneStatus.VisualReady);
        project.Scenes[0].Assets.RemoveAll(
            asset => asset.Type == AssetType.Subtitle);

        var issue = RenderReadiness.FindIssue(
            project.Scenes,
            requireSubtitles: true);

        Assert.Equal(
            "Gere novamente a narração da cena 1 para criar a legenda.",
            issue);
    }

    [Fact]
    public void RenderReadinessAllowsMissingSubtitleWhenDisabled()
    {
        var project = CreateReadyProject(
            ProjectStatus.WaitingApproval,
            SceneStatus.VisualReady);
        project.Scenes[0].Assets.RemoveAll(
            asset => asset.Type == AssetType.Subtitle);

        var issue = RenderReadiness.FindIssue(
            project.Scenes,
            requireSubtitles: false);

        Assert.Null(issue);
    }

    [Fact]
    public void RenderReadinessExplainsHowToFixDurationMismatch()
    {
        var project = CreateReadyProject(
            ProjectStatus.WaitingApproval,
            SceneStatus.NeedsReview);
        project.Scenes[0].AudioDurationSeconds = 10.5;
        project.Scenes[0].VideoDurationSeconds = 8;

        var issue = RenderReadiness.FindIssue(
            project.Scenes,
            requireSubtitles: false);

        Assert.Equal(
            "A cena 1 precisa de ajuste. A narração dura 10.5s, mas o vídeo " +
            "dura 8.0s. Gere outro visual para buscar uma duração compatível " +
            "sem refazer o áudio. Encurte a narração somente se não houver " +
            "outro visual disponível.",
            issue);
    }

    [Theory]
    [InlineData(9.5, 8, false)]
    [InlineData(9.6, 8, true)]
    public void DurationReviewUsesConfiguredTolerance(
        double audioDuration,
        double videoDuration,
        bool expected)
    {
        var scene = new Scene
        {
            AudioDurationSeconds = audioDuration,
            VideoDurationSeconds = videoDuration
        };

        Assert.Equal(
            expected,
            RenderReadiness.NeedsDurationReview(scene));
    }

    private static AbandonedJobRecoveryService CreateService(
        VideoMakerDbContext db) =>
        new(
            db,
            Options.Create(new WorkerOptions
            {
                AbandonedJobTimeoutMinutes = 30
            }),
            NullLogger<AbandonedJobRecoveryService>.Instance);

    private static VideoMakerDbContext CreateDatabase()
    {
        var options = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        return new VideoMakerDbContext(options);
    }

    private static VideoProject CreateReadyProject(
        ProjectStatus projectStatus,
        SceneStatus sceneStatus)
    {
        var project = new VideoProject
        {
            Title = "Projeto",
            OriginalQuestion = "Pergunta",
            Status = projectStatus,
            ProgressPercent = projectStatus == ProjectStatus.Rendering ? 92 : 90
        };
        var scene = new Scene
        {
            ProjectId = project.Id,
            Order = 1,
            Narration = "Narração",
            Prompt = "Visual",
            DurationSeconds = 6,
            AudioDurationSeconds = 6,
            VideoDurationSeconds = 6,
            Status = sceneStatus
        };
        scene.Assets.AddRange([
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Audio,
                FilePath = "audio.mp3"
            },
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Subtitle,
                FilePath = "subtitle.srt"
            },
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Image,
                FilePath = "visual.jpg"
            }
        ]);
        project.Scenes.Add(scene);
        return project;
    }
}

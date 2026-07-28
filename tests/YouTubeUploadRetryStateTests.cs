using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class YouTubeUploadRetryStateTests
{
    [Fact]
    public void FailedUploadCanReuseRenderedVideo()
    {
        var project = new VideoProject
        {
            FinalVideoPath = "projects/test/output/final.mp4",
            LastError = "Falha no envio."
        };
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.UploadYouTube,
            Status = JobStatus.Failed,
            Error = "Quota do YouTube excedida."
        });

        var state = YouTubeUploadRetryState.From(project);

        Assert.True(state.IsRetryable);
        Assert.Equal("Quota do YouTube excedida.", state.Error);
        Assert.Equal(
            "projects/test/output/final.mp4",
            project.FinalVideoPath);
    }

    [Fact]
    public void PendingRetrySupersedesPreviousFailure()
    {
        var project = new VideoProject
        {
            FinalVideoPath = "projects/test/output/final.mp4"
        };
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.UploadYouTube,
            Status = JobStatus.Failed,
            CreatedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
        });
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.UploadYouTube,
            Status = JobStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        });

        var state = YouTubeUploadRetryState.From(project);

        Assert.False(state.IsRetryable);
        Assert.Null(state.Error);
    }
}

using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed record YouTubeUploadRetryState(
    bool IsRetryable,
    string? Error)
{
    public static YouTubeUploadRetryState From(VideoProject project)
    {
        var latestUpload = project.Jobs
            .Where(job => job.Type == JobType.UploadYouTube)
            .OrderByDescending(job => job.CreatedAt)
            .FirstOrDefault();
        var isRetryable =
            latestUpload?.Status == JobStatus.Failed &&
            !string.IsNullOrWhiteSpace(project.FinalVideoPath) &&
            (string.IsNullOrWhiteSpace(project.YouTubeVideoId) ||
             !project.YouTubeThumbnailUploaded);
        return new YouTubeUploadRetryState(
            isRetryable,
            isRetryable
                ? latestUpload?.Error ?? project.LastError
                : null);
    }
}

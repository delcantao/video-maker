using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web.Pages.Shorts;

public sealed class IndexModel(
    VideoMakerDbContext db,
    IShortsAutomationService automation,
    ICommentProvider commentProvider,
    IYouTubeService youTube,
    IYouTubeAccessTokenProvider youTubeTokens,
    IOptions<ShortsOptions> options) : PageModel
{
    public ShortsOptions Options { get; } = options.Value;
    public ShortsDashboard Dashboard { get; private set; } =
        ShortsDashboard.Empty;
    public bool CommentProviderConfigured { get; private set; }
    public bool YouTubeAuthenticated { get; private set; }
    public bool YouTubeConnected { get; private set; }
    public YouTubeConnectedAccount? YouTubeAccount { get; private set; }
    public string? OperationMessage { get; private set; }
    public bool OperationFailed { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken) =>
        await LoadAsync(cancellationToken);

    public async Task<IActionResult> OnGetDashboardAsync(
        CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken);
        return Partial("_Dashboard", this);
    }

    public Task<IActionResult> OnPostImportAsync(
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            async token =>
            {
                var count = await automation.ImportCommentsAsync(token);
                return $"{count} comentário(s) novo(s) importado(s).";
            },
            cancellationToken);

    public Task<IActionResult> OnPostProcessAsync(
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            async token =>
            {
                var count = await automation.ProcessCommentsAsync(token);
                return $"{count} comentário(s) analisado(s).";
            },
            cancellationToken);

    public Task<IActionResult> OnPostQueueAsync(
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            async token =>
            {
                var count = await automation.QueueTopQuestionsAsync(token);
                return $"{count} Short(s) colocado(s) na fila.";
            },
            cancellationToken);

    public Task<IActionResult> OnPostAdvanceAsync(
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            async token =>
            {
                var count = await automation.AdvanceJobsAsync(token);
                return $"{count} etapa(s) do pipeline avançada(s).";
            },
            cancellationToken);

    public Task<IActionResult> OnPostRunAsync(
        CancellationToken cancellationToken) =>
        ExecuteAsync(
            async token =>
            {
                var result = await automation.RunCycleAsync(token);
                return
                    $"Ciclo concluído: {result.Imported} importado(s), " +
                    $"{result.QuestionsProcessed} analisado(s), " +
                    $"{result.VideosQueued} enfileirado(s) e " +
                    $"{result.JobsAdvanced} etapa(s) avançada(s).";
            },
            cancellationToken);

    private async Task<IActionResult> ExecuteAsync(
        Func<CancellationToken, Task<string>> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            OperationMessage = await operation(cancellationToken);
        }
        catch (Exception exception)
        {
            OperationFailed = true;
            OperationMessage = exception is ProviderException provider
                ? provider.UserMessage
                : exception.Message;
        }

        await LoadAsync(cancellationToken);
        return Partial("_Dashboard", this);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        CommentProviderConfigured = commentProvider.IsConfigured;
        YouTubeAuthenticated = await youTube.IsConnectedAsync(
            cancellationToken);
        YouTubeAccount = YouTubeAuthenticated
            ? await youTube.GetConnectedAccountAsync(cancellationToken)
            : null;
        YouTubeConnected =
            YouTubeAuthenticated &&
            await youTubeTokens.HasScopeAsync(
                YouTubeService.CommentsScope,
                cancellationToken);
        var comments = await db.Comments.CountAsync(cancellationToken);
        var rejected = await db.Comments.CountAsync(
            item => item.Status == CommentProcessingStatus.Rejected,
            cancellationToken);
        var pendingComments = await db.Comments.CountAsync(
            item => item.Status == CommentProcessingStatus.Imported,
            cancellationToken);
        var questions = await db.Questions.CountAsync(cancellationToken);
        var clusters = await db.QuestionClusters.CountAsync(
            cancellationToken);
        var generated = await db.GeneratedVideos.CountAsync(
            cancellationToken);
        var published = await db.GeneratedVideos.CountAsync(
            item => item.Status == GeneratedVideoStatus.Published,
            cancellationToken);
        var errors = await db.GeneratedVideos.CountAsync(
            item => item.Status == GeneratedVideoStatus.Failed,
            cancellationToken);
        errors += await db.Comments.CountAsync(
            item => item.Status == CommentProcessingStatus.Error,
            cancellationToken);
        var apiCost = await db.VideoApiUsages
            .Where(item =>
                item.Video.Kind == ProjectKind.YouTubeShort)
            .SumAsync(
                item => (decimal?)(item.ReconciledCost ??
                                   item.EstimatedCost ??
                                   item.MarginalCost ??
                                   item.AllocatedCost),
                cancellationToken) ?? 0;
        var embeddingCost = await db.Embeddings.SumAsync(
            item => (decimal?)item.EstimatedCost,
            cancellationToken) ?? 0;
        var normalizationCost = await db.Questions
            .Where(item =>
                item.Source == ContentSource.Manual &&
                (item.Cluster == null ||
                 !item.Cluster.GeneratedVideos.Any(video =>
                     video.ProjectId != null)))
            .SumAsync(
                item => (decimal?)item.NormalizationEstimatedCost,
                cancellationToken) ?? 0;
        var totalCost = apiCost + embeddingCost + normalizationCost;
        var averageCost = await db.GeneratedVideos
            .Where(item =>
                item.Status == GeneratedVideoStatus.Published)
            .AverageAsync(
                item => (decimal?)item.EstimatedCost,
                cancellationToken) ?? 0;
        var averageProcessing = await db.GeneratedVideos
            .Where(item => item.ProcessingSeconds != null)
            .AverageAsync(
                item => (double?)item.ProcessingSeconds,
                cancellationToken) ?? 0;
        var latestComments = await db.Comments
            .AsNoTracking()
            .OrderByDescending(item => item.PublishedAt)
            .Take(8)
            .Select(item => new CommentDashboardItem(
                item.AuthorName,
                item.Text,
                item.LikeCount,
                item.Status,
                item.RejectionReason,
                item.Url))
            .ToListAsync(cancellationToken);
        var topClusters = await db.QuestionClusters
            .AsNoTracking()
            .OrderByDescending(item => item.Score)
            .Take(8)
            .Select(item => new ClusterDashboardItem(
                item.ConsolidatedQuestion,
                item.PeopleCount,
                item.TotalLikes,
                item.Score,
                item.Status))
            .ToListAsync(cancellationToken);
        var latestVideos = await db.GeneratedVideos
            .AsNoTracking()
            .OrderByDescending(item => item.CreatedAt)
            .Take(8)
            .Select(item => new GeneratedVideoDashboardItem(
                item.Id,
                item.QuestionCluster.ConsolidatedQuestion,
                item.Status,
                item.EstimatedCost,
                item.ProcessingSeconds,
                item.YouTubeUrl,
                item.Error,
                item.ProjectId))
            .ToListAsync(cancellationToken);
        Dashboard = new ShortsDashboard(
            comments,
            rejected,
            pendingComments,
            questions,
            clusters,
            generated,
            published,
            errors,
            totalCost,
            averageCost,
            averageProcessing,
            latestComments,
            topClusters,
            latestVideos);
    }
}

public sealed record ShortsDashboard(
    int Comments,
    int RejectedComments,
    int PendingComments,
    int Questions,
    int Clusters,
    int GeneratedVideos,
    int PublishedVideos,
    int Errors,
    decimal TotalCost,
    decimal AverageCost,
    double AverageProcessingSeconds,
    IReadOnlyList<CommentDashboardItem> LatestComments,
    IReadOnlyList<ClusterDashboardItem> TopClusters,
    IReadOnlyList<GeneratedVideoDashboardItem> LatestVideos)
{
    public static ShortsDashboard Empty { get; } =
        new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, [], [], []);
}

public sealed record CommentDashboardItem(
    string Author,
    string Text,
    int Likes,
    CommentProcessingStatus Status,
    string? RejectionReason,
    string Url);

public sealed record ClusterDashboardItem(
    string Question,
    int PeopleCount,
    int Likes,
    double Score,
    QuestionClusterStatus Status);

public sealed record GeneratedVideoDashboardItem(
    Guid Id,
    string Question,
    GeneratedVideoStatus Status,
    decimal Cost,
    int? ProcessingSeconds,
    string? YouTubeUrl,
    string? Error,
    Guid? ProjectId);

using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Web.Pages;

public sealed record ProjectListItem(
    Guid Id,
    string Title,
    string Question,
    ProjectStatus Status,
    int ProgressPercent,
    DateTimeOffset CreatedAt,
    int SceneCount);

public sealed record ProjectWorkspaceViewModel(
    Guid Id,
    string Title,
    string Question,
    string CharacterName,
    ProjectStatus Status,
    int ProgressPercent,
    DateTimeOffset UpdatedAt,
    string? LastError,
    string? FinalVideoPath,
    bool BurnSubtitles,
    string? ThumbnailPath,
    string? ThumbnailQuestion,
    string? ThumbnailProvider,
    string? ThumbnailModel,
    string? InstagramThumbnailPath,
    string? InstagramThumbnailQuestion,
    string? InstagramThumbnailProvider,
    string? InstagramThumbnailModel,
    bool YouTubeConfigured,
    bool YouTubeConnected,
    YouTubeConnectedAccount? YouTubeAccount,
    string? YouTubeUrl,
    bool YouTubeThumbnailUploaded,
    string? YouTubeUploadWarning,
    bool YouTubeUploadFailed,
    string? YouTubeUploadError,
    bool CanUploadToYouTube,
    string? Script,
    ProviderDiagnostics Providers,
    VideoCostSummary Costs,
    IReadOnlyList<SceneViewModel> Scenes,
    bool IsBusy,
    bool CanRender,
    string? RenderBlockReason);

public sealed record YouTubeAccountBadgeViewModel(
    YouTubeConnectedAccount Account,
    string ConnectUrl,
    string Label);

public sealed record SceneViewModel(
    Guid Id,
    int Order,
    string Narration,
    double DurationSeconds,
    VisualType VisualType,
    string Prompt,
    string Caption,
    SceneStatus Status,
    string? VisualPath,
    AssetType? VisualAssetType,
    string? AudioPath,
    double? AudioDurationSeconds,
    double? VideoDurationSeconds,
    string? AudioProvider,
    string? AudioModel,
    string? VisualProvider,
    string? VisualModel,
    string? VisualSourceUrl,
    string? VisualAuthorName,
    string? VisualAuthorUrl,
    string? VisualLicenseName,
    string? VisualLicenseUrl,
    string? ErrorMessage,
    int AttemptCount);

namespace VideoMaker.Domain;

public sealed class VideoProject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? CharacterId { get; set; }
    public string? CharacterName { get; set; }
    public string? CharacterSystemPrompt { get; set; }
    public string? VoiceProvider { get; set; }
    public string? VoiceId { get; set; }
    public ProjectKind Kind { get; set; } = ProjectKind.Standard;
    public string? GenerationNotes { get; set; }
    public string? AspectRatio { get; set; }
    public int? OutputWidth { get; set; }
    public int? OutputHeight { get; set; }
    public bool BurnSubtitles { get; set; }
    public int? DesiredDurationSeconds { get; set; }
    public int? TargetSceneCount { get; set; }
    public int? MinSceneDurationSeconds { get; set; }
    public int? MaxSceneDurationSeconds { get; set; }
    public string? TextModel { get; set; }
    public string? SpeechModel { get; set; }
    public string? VideoModel { get; set; }
    public string Title { get; set; } = "";
    public string OriginalQuestion { get; set; } = "";
    public ProjectStatus Status { get; set; } = ProjectStatus.Draft;
    public int ProgressPercent { get; set; }
    public string? FinalVideoPath { get; set; }
    public string? ThumbnailPath { get; set; }
    public string? ThumbnailBackgroundPath { get; set; }
    public string? ThumbnailQuestion { get; set; }
    public string? ThumbnailProvider { get; set; }
    public string? ThumbnailModel { get; set; }
    public string? InstagramThumbnailPath { get; set; }
    public string? InstagramThumbnailBackgroundPath { get; set; }
    public string? InstagramThumbnailQuestion { get; set; }
    public string? InstagramThumbnailProvider { get; set; }
    public string? InstagramThumbnailModel { get; set; }
    public string? YouTubeVideoId { get; set; }
    public string? YouTubeUrl { get; set; }
    public DateTimeOffset? YouTubeUploadedAt { get; set; }
    public bool YouTubeThumbnailUploaded { get; set; }
    public string? YouTubeUploadWarning { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Character? Character { get; set; }
    public Script? Script { get; set; }
    public List<Scene> Scenes { get; set; } = [];
    public List<ProjectJob> Jobs { get; set; } = [];
    public List<VideoApiUsage> ApiUsages { get; set; } = [];
    public GeneratedVideo? GeneratedShort { get; set; }
}

public sealed class Script
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = "";
    public string Hook { get; set; } = "";
    public string FullText { get; set; } = "";
    public string Conclusion { get; set; } = "";
    public string YouTubeDescription { get; set; } = "";
    public string YouTubeHashtags { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public VideoProject Project { get; set; } = null!;
}

public sealed class Scene
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public int Order { get; set; }
    public string Narration { get; set; } = "";
    public double DurationSeconds { get; set; }
    public VisualType VisualType { get; set; } = VisualType.AiImage;
    public string Prompt { get; set; } = "";
    public string Caption { get; set; } = "";
    public SceneStatus Status { get; set; } = SceneStatus.Pending;
    public double? AudioDurationSeconds { get; set; }
    public double? VideoDurationSeconds { get; set; }
    public string? AlignmentFilePath { get; set; }
    public string? ExternalJobId { get; set; }
    public string? ErrorMessage { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public VideoProject Project { get; set; } = null!;
    public List<Asset> Assets { get; set; } = [];
    public List<VideoApiUsage> ApiUsages { get; set; } = [];
}

public sealed class Asset
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SceneId { get; set; }
    public AssetType Type { get; set; }
    public string FilePath { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExternalJobId { get; set; }
    public double? DurationSeconds { get; set; }
    public string? SourceMetadataJson { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Scene Scene { get; set; } = null!;
}

public sealed class ProjectJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid? SceneId { get; set; }
    public JobType Type { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? AvailableAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public VideoProject Project { get; set; } = null!;
}

public sealed class YouTubeCredential
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ProtectedAccessToken { get; set; } = "";
    public string? ProtectedRefreshToken { get; set; }
    public DateTimeOffset AccessTokenExpiresAt { get; set; }
    public string Scope { get; set; } = "";
    public string TokenType { get; set; } = "Bearer";
    public string? ChannelId { get; set; }
    public string? ChannelTitle { get; set; }
    public string? ChannelThumbnailUrl { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public enum ProjectStatus
{
    Draft,
    Generating,
    WaitingApproval,
    Rendering,
    Publishing,
    Completed,
    Error
}

public enum ProjectKind
{
    Standard,
    YouTubeShort,
    LongForm
}

public enum SceneStatus
{
    Pending,
    ScriptReady,
    AudioGenerating,
    AudioReady,
    VisualGenerating,
    VisualReady,
    NeedsReview,
    Approved,
    Failed
}

public enum VisualType
{
    AiVideo,
    AiImage,
    Diagram,
    StockVideo,
    Title
}

public enum AssetType
{
    Audio,
    Image,
    Video,
    Subtitle
}

public enum JobType
{
    GenerateDraft,
    GenerateScript,
    GenerateScenes,
    GenerateAudio,
    GenerateAssets,
    GenerateThumbnail,
    GenerateInstagramThumbnail,
    Render,
    UploadYouTube,
    RegenerateScene,
    RegenerateSceneAudio,
    RegenerateSceneVisual
}

public enum JobStatus
{
    Pending,
    Running,
    Completed,
    Failed
}

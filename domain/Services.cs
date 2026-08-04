namespace VideoMaker.Domain;

public interface ITextGenerationService
{
    Task<GeneratedScript> GenerateScriptAsync(
        ScriptGenerationRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<GeneratedScene>> GenerateScenesAsync(
        SceneGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class ScriptGenerationRequest
{
    public Guid ProjectId { get; set; }
    public int Attempt { get; set; } = 1;
    public string OriginalQuestion { get; set; } = "";
    public string Language { get; set; } = "pt-BR";
    public int DesiredDurationSeconds { get; set; } = 60;
    public string TargetAudience { get; set; } = "público geral";
    public string Style { get; set; } = "educativo, claro e direto";
    public string? Notes { get; set; }
    public string? CharacterSystemPrompt { get; set; }
    public string? Model { get; set; }
    public bool UseNaturalLength { get; set; }
}

public sealed class GeneratedScript
{
    public string Title { get; set; } = "";
    public string Hook { get; set; } = "";
    public string FullNarration { get; set; } = "";
    public string Conclusion { get; set; } = "";
    public string YouTubeDescription { get; set; } = "";
    public IReadOnlyList<string> YouTubeHashtags { get; set; } = [];
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
}

public sealed class SceneGenerationRequest
{
    public Guid ProjectId { get; set; }
    public int Attempt { get; set; } = 1;
    public string OriginalQuestion { get; set; } = "";
    public string Script { get; set; } = "";
    public int DesiredDurationSeconds { get; set; } = 60;
    public int TargetSceneCount { get; set; } = 12;
    public int MinSceneDurationSeconds { get; set; } = 3;
    public int MaxSceneDurationSeconds { get; set; } = 6;
    public string VideoFormat { get; set; } = "16:9";
    public string? Model { get; set; }
    public bool PreferStockMedia { get; set; }
    public int StockMediaTargetPercent { get; set; } = 75;
    public bool ReplaceStaticImagesWithAiVideo { get; set; }
    public int MaxAiVideoScenes { get; set; } = 2;
}

public sealed class GeneratedScene
{
    public int Order { get; set; }
    public string Narration { get; set; } = "";
    public string VisualType { get; set; } = "";
    public string VisualPrompt { get; set; } = "";
    public string Caption { get; set; } = "";
    public int SuggestedVideoDurationSeconds { get; set; }
}

public interface ITextToSpeechService
{
    Task<SpeechGenerationResult> GenerateAsync(
        SpeechGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class SpeechGenerationRequest
{
    public Guid ProjectId { get; set; }
    public Guid SceneId { get; set; }
    public int Attempt { get; set; } = 1;
    public string Text { get; set; } = "";
    public string? PreviousText { get; set; }
    public string? NextText { get; set; }
    public double TargetDurationSeconds { get; set; }
    public string? VoiceProvider { get; set; }
    public string? VoiceId { get; set; }
    public string? Model { get; set; }
}

public sealed class SpeechGenerationResult
{
    public string AudioFilePath { get; set; } = "";
    public double DurationSeconds { get; set; }
    public IReadOnlyList<SpeechAlignmentItem> Alignment { get; set; } = [];
    public string? AlignmentFilePath { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
}

public sealed class SpeechAlignmentItem
{
    public string Text { get; set; } = "";
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
}

public interface IVideoGenerationService
{
    Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class VideoGenerationRequest
{
    public Guid ProjectId { get; set; }
    public Guid SceneId { get; set; }
    public int Attempt { get; set; } = 1;
    public string Prompt { get; set; } = "";
    public int DurationSeconds { get; set; }
    public double? TargetDurationSeconds { get; set; }
    public string AspectRatio { get; set; } = "16:9";
    public string Resolution { get; set; } = "1080p";
    public string? FirstFrameImagePath { get; set; }
    public string? Model { get; set; }
    public IReadOnlyCollection<StockMediaAssetIdentity>
        ExcludedStockMediaAssets { get; set; } = [];
}

public sealed class VideoGenerationResult
{
    public string VideoFilePath { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExternalJobId { get; set; }
    public int DurationSeconds { get; set; }
    public StockMediaAsset? SourceAsset { get; set; }
}

public interface IImageGenerationService
{
    Task<ImageGenerationResult> GenerateAsync(
        ImageGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class ImageGenerationRequest
{
    public Guid ProjectId { get; set; }
    public Guid SceneId { get; set; }
    public string Prompt { get; set; } = "";
    public string AspectRatio { get; set; } = "16:9";
    public IReadOnlyCollection<StockMediaAssetIdentity>
        ExcludedStockMediaAssets { get; set; } = [];
}

public sealed class ImageGenerationResult
{
    public string ImageFilePath { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExternalJobId { get; set; }
    public StockMediaAsset? SourceAsset { get; set; }
}

public interface IThumbnailBackgroundGenerationService
{
    Task<ThumbnailBackgroundGenerationResult> GenerateAsync(
        ThumbnailBackgroundGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class ThumbnailBackgroundGenerationRequest
{
    public Guid ProjectId { get; set; }
    public int Attempt { get; set; } = 1;
    public string Prompt { get; set; } = "";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
}

public sealed class ThumbnailBackgroundGenerationResult
{
    public byte[] ImageBytes { get; set; } = [];
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExternalRequestId { get; set; }
}

public interface IThumbnailGenerationService
{
    Task<ThumbnailGenerationResult> GenerateAsync(
        ThumbnailGenerationRequest request,
        CancellationToken cancellationToken);
}

public sealed class ThumbnailGenerationRequest
{
    public Guid ProjectId { get; set; }
    public int Attempt { get; set; } = 1;
    public ThumbnailFormat Format { get; set; } = ThumbnailFormat.YouTube;
    public string OriginalQuestion { get; set; } = "";
    public string VideoTitle { get; set; } = "";
    public IReadOnlyList<string> ScenePrompts { get; set; } = [];
}

public sealed class ThumbnailGenerationResult
{
    public string ThumbnailFilePath { get; set; } = "";
    public string BackgroundFilePath { get; set; } = "";
    public string Question { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ExternalRequestId { get; set; }
}

public enum ThumbnailFormat
{
    YouTube,
    Instagram
}

public interface IYouTubeService
{
    bool IsConfigured { get; }

    string CreateAuthorizationUrl(string state);

    Task CompleteAuthorizationAsync(
        string authorizationCode,
        CancellationToken cancellationToken);

    Task<bool> IsConnectedAsync(CancellationToken cancellationToken);

    Task<bool> HasUploadPermissionAsync(
        CancellationToken cancellationToken);

    Task<bool> HasCommentsPermissionAsync(
        CancellationToken cancellationToken);

    Task<YouTubeConnectedAccount?> GetConnectedAccountAsync(
        CancellationToken cancellationToken);

    Task<YouTubePublishResult> PublishAsync(
        YouTubePublishRequest request,
        CancellationToken cancellationToken);
}

public sealed record YouTubeConnectedAccount(
    string? ChannelId,
    string? ChannelTitle,
    string? ThumbnailUrl,
    bool RequiresReconnect)
{
    public bool IsIdentified =>
        !string.IsNullOrWhiteSpace(ChannelId) &&
        !string.IsNullOrWhiteSpace(ChannelTitle);
}

public sealed class YouTubePublishRequest
{
    public Guid ProjectId { get; set; }
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string VideoFilePath { get; set; } = "";
    public string? ThumbnailFilePath { get; set; }
    public string? ExistingVideoId { get; set; }
}

public sealed class YouTubePublishResult
{
    public string VideoId { get; set; } = "";
    public string VideoUrl { get; set; } = "";
    public DateTimeOffset UploadedAt { get; set; }
    public bool ThumbnailUploaded { get; set; }
    public string? Warning { get; set; }
}

public interface IVideoRenderer
{
    Task<string> RenderAsync(
        VideoProject project,
        IReadOnlyList<Scene> scenes,
        CancellationToken cancellationToken);
}

public interface IProjectPipeline
{
    Task ExecuteAsync(ProjectJob job, CancellationToken cancellationToken);
}

public sealed class ProviderException(
    string userMessage,
    bool isTransient = false,
    Exception? innerException = null)
    : Exception(userMessage, innerException)
{
    public string UserMessage { get; } = userMessage;
    public bool IsTransient { get; } = isTransient;
}

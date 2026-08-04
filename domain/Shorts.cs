using Pgvector;

namespace VideoMaker.Domain;

public sealed class Comment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? QuestionId { get; set; }
    public string Provider { get; set; } = "";
    public string ExternalCommentId { get; set; } = "";
    public string VideoExternalId { get; set; } = "";
    public string AuthorName { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTimeOffset PublishedAt { get; set; }
    public int LikeCount { get; set; }
    public int ReplyCount { get; set; }
    public string Url { get; set; } = "";
    public CommentProcessingStatus Status { get; set; } =
        CommentProcessingStatus.Imported;
    public string? RejectionReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Question? Question { get; set; }
}

public sealed class Question
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid? ClusterId { get; set; }
    public Guid? DuplicateOfQuestionId { get; set; }
    public Guid? CharacterId { get; set; }
    public Guid? IdempotencyKey { get; set; }
    public ContentSource Source { get; set; } = ContentSource.YouTubeComment;
    public ProjectKind TargetKind { get; set; } = ProjectKind.YouTubeShort;
    public ContentPriority Priority { get; set; } = ContentPriority.Normal;
    public string RawInput { get; set; } = "";
    public string Text { get; set; } = "";
    public string NormalizedText { get; set; } = "";
    public string? ProvisionalTitle { get; set; }
    public string? Subject { get; set; }
    public string? Category { get; set; }
    public string? Approach { get; set; }
    public string? Hook { get; set; }
    public string? MainPointsJson { get; set; }
    public string? KeywordsJson { get; set; }
    public string? SearchTermsJson { get; set; }
    public int? SuggestedDurationSeconds { get; set; }
    public string? Complexity { get; set; }
    public bool GenerateImmediately { get; set; }
    public bool HasDifferentApproach { get; set; }
    public string? CreatedBy { get; set; }
    public string? NormalizationProvider { get; set; }
    public string? NormalizationModel { get; set; }
    public long? NormalizationInputTokens { get; set; }
    public long? NormalizationOutputTokens { get; set; }
    public decimal NormalizationEstimatedCost { get; set; }
    public long? NormalizationProcessingMilliseconds { get; set; }
    public string? ProcessingError { get; set; }
    public QuestionStatus Status { get; set; } = QuestionStatus.Detected;
    public double RelevanceScore { get; set; }
    public double GeneralInterestScore { get; set; }
    public double? DuplicateSimilarity { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public QuestionCluster? Cluster { get; set; }
    public Question? DuplicateOfQuestion { get; set; }
    public Character? Character { get; set; }
    public List<Question> Duplicates { get; set; } = [];
    public List<Comment> Comments { get; set; } = [];
    public Embedding? Embedding { get; set; }
}

public sealed class QuestionCluster
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string ConsolidatedQuestion { get; set; } = "";
    public int PeopleCount { get; set; }
    public int TotalLikes { get; set; }
    public int TotalReplies { get; set; }
    public double NoveltyScore { get; set; }
    public double RelevanceScore { get; set; }
    public double GeneralInterestScore { get; set; }
    public double Score { get; set; }
    public QuestionClusterStatus Status { get; set; } =
        QuestionClusterStatus.Ready;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<Question> Questions { get; set; } = [];
    public List<GeneratedVideo> GeneratedVideos { get; set; } = [];
}

public sealed class Embedding
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuestionId { get; set; }
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public int Dimensions { get; set; }
    public Vector Values { get; set; } = new(Array.Empty<float>());
    public long InputTokens { get; set; }
    public decimal EstimatedCost { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public Question Question { get; set; } = null!;
}

public sealed class GeneratedVideo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid QuestionClusterId { get; set; }
    public Guid? ProjectId { get; set; }
    public ContentSource Source { get; set; } = ContentSource.YouTubeComment;
    public ProjectKind Kind { get; set; } = ProjectKind.YouTubeShort;
    public GeneratedVideoStatus Status { get; set; } =
        GeneratedVideoStatus.Queued;
    public string TextModel { get; set; } = "";
    public string EmbeddingModel { get; set; } = "";
    public string VoiceModel { get; set; } = "";
    public string VideoModel { get; set; } = "";
    public string? YouTubeVideoId { get; set; }
    public string? YouTubeUrl { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public int? ProcessingSeconds { get; set; }
    public decimal EstimatedCost { get; set; }
    public string Currency { get; set; } = "USD";
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public QuestionCluster QuestionCluster { get; set; } = null!;
    public VideoProject? Project { get; set; }
    public List<VideoGenerationJob> Jobs { get; set; } = [];
    public List<Publication> Publications { get; set; } = [];
}

public sealed class VideoGenerationJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GeneratedVideoId { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public string Step { get; set; } = "create_project";
    public int Attempts { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset? AvailableAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public GeneratedVideo GeneratedVideo { get; set; } = null!;
}

public sealed class Publication
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid GeneratedVideoId { get; set; }
    public string Provider { get; set; } = "YouTube";
    public string ExternalVideoId { get; set; } = "";
    public string Url { get; set; } = "";
    public PublicationStatus Status { get; set; } = PublicationStatus.Published;
    public DateTimeOffset? PublishedAt { get; set; }
    public string? Error { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public GeneratedVideo GeneratedVideo { get; set; } = null!;
}

public enum CommentProcessingStatus
{
    Imported,
    Rejected,
    QuestionDetected,
    Processed,
    Error
}

public enum QuestionStatus
{
    Draft,
    Analyzing,
    Detected,
    Unique,
    Duplicate,
    NeedsReview,
    Approved,
    Rejected,
    Grouped,
    Selected,
    Answered,
    Failed
}

public enum QuestionClusterStatus
{
    Review,
    Ready,
    Queued,
    Processing,
    Published,
    Failed
}

public enum GeneratedVideoStatus
{
    Queued,
    Generating,
    Rendering,
    ReadyToPublish,
    Publishing,
    Published,
    Failed
}

public enum PublicationStatus
{
    Pending,
    Published,
    Failed
}

public enum ContentSource
{
    YouTubeComment,
    Manual,
    EditorialQueue
}

public enum ContentPriority
{
    Normal,
    High,
    Mandatory
}

public sealed record ImportedComment(
    string Provider,
    string ExternalCommentId,
    string VideoExternalId,
    string AuthorName,
    string Text,
    DateTimeOffset PublishedAt,
    int LikeCount,
    int ReplyCount,
    string Url);

public sealed record EmbeddingGenerationResult(
    string Provider,
    string Model,
    Vector Values,
    long InputTokens,
    decimal EstimatedCost);

public sealed class ManualContentIdeaBrief
{
    public string NormalizedQuestion { get; set; } = "";
    public string ProvisionalTitle { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Category { get; set; } = "";
    public string Approach { get; set; } = "";
    public string Hook { get; set; } = "";
    public IReadOnlyList<string> MainPoints { get; set; } = [];
    public IReadOnlyList<string> Keywords { get; set; } = [];
    public int SuggestedDurationSeconds { get; set; }
    public string Complexity { get; set; } = "";
    public IReadOnlyList<string> SearchTerms { get; set; } = [];
}

public sealed record ContentIdeaNormalizationRequest(
    string RawInput,
    string? ExistingQuestion = null,
    string? ExistingApproach = null,
    bool GenerateAlternativeApproach = false);

public sealed record ContentIdeaNormalizationResult(
    ManualContentIdeaBrief Brief,
    string Provider,
    string Model,
    long InputTokens,
    long OutputTokens,
    string? RawUsageJson = null);

public sealed record CreateManualContentIdeaRequest(
    string Idea,
    Guid? CharacterId,
    ContentPriority Priority,
    bool GenerateNow,
    Guid IdempotencyKey,
    string CreatedBy,
    ProjectKind Kind = ProjectKind.YouTubeShort,
    ContentSource Source = ContentSource.Manual,
    bool RejectDuplicates = false,
    bool DeferAnalysis = false);

public sealed record ManualContentIdeaResult(
    Guid QuestionId,
    QuestionStatus Status,
    bool HasDuplicates,
    bool Enqueued,
    string? Message = null);

public sealed record ManualContentDuplicate(
    Guid QuestionId,
    string Question,
    ContentSource Source,
    QuestionStatus Status,
    double Similarity,
    string? PublishedVideoUrl,
    string? Approach);

public interface IContentIdeaNormalizationProvider
{
    Task<ContentIdeaNormalizationResult> NormalizeAsync(
        ContentIdeaNormalizationRequest request,
        CancellationToken cancellationToken);
}

public interface IManualContentIdeaService
{
    Task<ManualContentIdeaResult> CreateAsync(
        CreateManualContentIdeaRequest request,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> UpdateAsync(
        Guid questionId,
        string idea,
        Guid? characterId,
        ContentPriority priority,
        ProjectKind kind,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> RetryAnalysisAsync(
        Guid questionId,
        CancellationToken cancellationToken);

    Task<int> AnalyzePendingEditorialQuestionsAsync(
        int maximumCount,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> ApproveAsync(
        Guid questionId,
        bool addDespiteDuplicate,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> ReplaceExistingAsync(
        Guid questionId,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> RejectAsync(
        Guid questionId,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> QueueAsync(
        Guid questionId,
        bool startImmediately,
        CancellationToken cancellationToken);

    Task<ManualContentIdeaResult> GenerateAlternativeApproachAsync(
        Guid questionId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ManualContentDuplicate>> GetDuplicatesAsync(
        Guid questionId,
        CancellationToken cancellationToken);
}

public sealed record ShortsCycleResult(
    int Imported,
    int QuestionsProcessed,
    int VideosQueued,
    int JobsAdvanced);

public interface ICommentProvider
{
    string ProviderName { get; }
    bool IsConfigured { get; }

    Task<IReadOnlyList<ImportedComment>> FetchOwnChannelCommentsAsync(
        DateTimeOffset? publishedAfter,
        CancellationToken cancellationToken);
}

public interface IEmbeddingProvider
{
    string ProviderName { get; }

    Task<EmbeddingGenerationResult> GenerateAsync(
        string text,
        CancellationToken cancellationToken);
}

public interface IYouTubeAccessTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);

    Task<bool> HasScopeAsync(
        string scope,
        CancellationToken cancellationToken);
}

public interface IShortsAutomationService
{
    Task<int> ImportCommentsAsync(CancellationToken cancellationToken);
    Task<int> ProcessCommentsAsync(CancellationToken cancellationToken);
    Task<int> QueueTopQuestionsAsync(CancellationToken cancellationToken);
    Task<int> QueueEditorialQuestionsAsync(
        CancellationToken cancellationToken);
    Task<bool> QueueQuestionAsync(
        Guid questionId,
        CancellationToken cancellationToken);
    Task<int> AdvanceJobsAsync(CancellationToken cancellationToken);
    Task<ShortsCycleResult> RunCycleAsync(CancellationToken cancellationToken);
}

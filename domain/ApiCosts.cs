namespace VideoMaker.Domain;

public static class ApiProviders
{
    public const string OpenAi = "OpenAI";
    public const string ElevenLabs = "ElevenLabs";
    public const string GoogleTts = "GoogleTTS";
    public const string Vidu = "Vidu";
    public const string GoogleVeo = "GoogleVeo";
}

public static class ApiOperations
{
    public const string GenerateScript = "generate_script";
    public const string GenerateScenes = "generate_scenes";
    public const string GenerateThumbnailTitle = "generate_thumbnail_title";
    public const string GenerateThumbnailBackground = "generate_thumbnail_background";
    public const string TextToSpeech = "text_to_speech";
    public const string TextToVideo = "text_to_video";
    public const string ImageToVideo = "image_to_video";
    public const string GenerateEmbedding = "generate_embedding";
    public const string NormalizeContentIdea = "normalize_content_idea";
}

public sealed class VideoApiUsage
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid VideoId { get; set; }
    public Guid? SceneId { get; set; }
    public string Provider { get; set; } = "";
    public string Operation { get; set; } = "";
    public string Model { get; set; } = "";
    public string? ServiceTier { get; set; }
    public string? ProviderRequestId { get; set; }
    public string? ProviderTaskId { get; set; }
    public string IdempotencyKey { get; set; } = "";
    public ApiUsageStatus Status { get; set; } = ApiUsageStatus.Started;
    public ApiCostStatus CostStatus { get; set; } = ApiCostStatus.Unknown;
    public int Attempt { get; set; } = 1;
    public long? InputTokens { get; set; }
    public long? CachedInputTokens { get; set; }
    public long? OutputTokens { get; set; }
    public decimal? CreditsUsed { get; set; }
    public decimal? OverageUnits { get; set; }
    public decimal? GeneratedSeconds { get; set; }
    public int? GeneratedItems { get; set; }
    public string? Resolution { get; set; }
    public bool? IncludesAudio { get; set; }
    public string? RawUsageJson { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public decimal? EstimatedCost { get; set; }
    public decimal? MarginalCost { get; set; }
    public decimal? AllocatedCost { get; set; }
    public decimal? ReconciledCost { get; set; }
    public string Currency { get; set; } = "USD";
    public Guid? PriceVersionId { get; set; }
    public DateTimeOffset StartedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ReconciledAt { get; set; }
    public string? ReconciliationSource { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public VideoProject Video { get; set; } = null!;
    public Scene? Scene { get; set; }
    public ApiPrice? PriceVersion { get; set; }
}

public sealed class ApiPrice
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Provider { get; set; } = "";
    public string Model { get; set; } = "";
    public string Operation { get; set; } = "";
    public string? Resolution { get; set; }
    public bool? IncludesAudio { get; set; }
    public string Unit { get; set; } = "";
    public decimal? InputTokenPricePerMillion { get; set; }
    public decimal? CachedInputTokenPricePerMillion { get; set; }
    public decimal? OutputTokenPricePerMillion { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal? SubscriptionPrice { get; set; }
    public decimal? IncludedUnits { get; set; }
    public decimal? OverageUnitPrice { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTimeOffset EffectiveFrom { get; set; }
    public DateTimeOffset? EffectiveTo { get; set; }
    public string? SourceUrl { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<VideoApiUsage> Usages { get; set; } = [];
}

public enum ApiUsageStatus
{
    Started,
    Completed,
    Failed,
    Cancelled,
    Unknown
}

public enum ApiCostStatus
{
    Unknown,
    NoCharge,
    Estimated,
    Reconciled
}

public sealed record ApiUsageStart(
    Guid VideoId,
    Guid? SceneId,
    string Provider,
    string Operation,
    string Model,
    int Attempt = 1,
    string? Resolution = null,
    bool? IncludesAudio = null,
    string? ServiceTier = null,
    string? IdempotencyKey = null);

public sealed record ApiUsageCompletion
{
    public string? ProviderRequestId { get; init; }
    public string? ProviderTaskId { get; init; }
    public string? Model { get; init; }
    public string? ServiceTier { get; init; }
    public long? InputTokens { get; init; }
    public long? CachedInputTokens { get; init; }
    public long? OutputTokens { get; init; }
    public decimal? CreditsUsed { get; init; }
    public decimal? OverageUnits { get; init; }
    public decimal? GeneratedSeconds { get; init; }
    public int? GeneratedItems { get; init; }
    public string? Resolution { get; init; }
    public bool? IncludesAudio { get; init; }
    public string? RawUsageJson { get; init; }
}

public interface IVideoApiUsageTracker
{
    Task<Guid> StartAsync(
        ApiUsageStart request,
        CancellationToken cancellationToken);

    Task CompleteAsync(
        Guid usageId,
        ApiUsageCompletion completion,
        CancellationToken cancellationToken);

    Task FailAsync(
        Guid usageId,
        string? errorCode,
        string? errorMessage,
        ApiUsageCompletion? completion,
        CancellationToken cancellationToken);

    Task CancelAsync(Guid usageId, CancellationToken cancellationToken);

    Task<VideoCostSummary> GetVideoSummaryAsync(
        Guid videoId,
        CancellationToken cancellationToken);
}

public sealed record ApiCostCalculation(
    decimal? EstimatedCost,
    decimal? MarginalCost,
    decimal? AllocatedCost)
{
    public static ApiCostCalculation Unknown { get; } =
        new(null, null, null);
}

public interface IApiCostCalculator
{
    string Provider { get; }
    ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price);
}

public interface IProviderCostReconciliationService
{
    string Provider { get; }

    Task ReconcileAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken);
}

public sealed record VideoCostSummary(
    Guid VideoId,
    decimal EstimatedCost,
    decimal MarginalCost,
    decimal AllocatedCost,
    decimal ReconciledCost,
    string Currency,
    int Calls,
    int FailedCalls,
    int Regenerations,
    int UnknownCostCalls,
    IReadOnlyList<ProviderCostSummary> Providers)
{
    public static VideoCostSummary Empty(Guid videoId) =>
        new(videoId, 0, 0, 0, 0, "USD", 0, 0, 0, 0, []);
}

public sealed record ProviderCostSummary(
    string Provider,
    decimal EstimatedCost,
    decimal MarginalCost,
    decimal AllocatedCost,
    decimal ReconciledCost,
    int Calls,
    int FailedCalls,
    int UnknownCostCalls,
    IReadOnlyList<OperationCostSummary> Operations);

public sealed record OperationCostSummary(
    string Operation,
    decimal EstimatedCost,
    decimal MarginalCost,
    decimal AllocatedCost,
    decimal ReconciledCost,
    int Calls,
    int FailedCalls,
    int UnknownCostCalls);

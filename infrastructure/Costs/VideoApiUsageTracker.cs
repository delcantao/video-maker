using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure.Costs;

public sealed class VideoApiUsageTracker(
    VideoMakerDbContext db,
    ApiCostCalculatorResolver calculatorResolver,
    ILogger<VideoApiUsageTracker> logger) : IVideoApiUsageTracker
{
    public async Task<Guid> StartAsync(
        ApiUsageStart request,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var usage = new VideoApiUsage
        {
            VideoId = request.VideoId,
            SceneId = request.SceneId,
            Provider = request.Provider.Trim(),
            Operation = request.Operation.Trim(),
            Model = request.Model.Trim(),
            ServiceTier = NullIfWhiteSpace(request.ServiceTier),
            Resolution = NullIfWhiteSpace(request.Resolution),
            IncludesAudio = request.IncludesAudio,
            Attempt = Math.Max(1, request.Attempt),
            IdempotencyKey = NullIfWhiteSpace(request.IdempotencyKey) ??
                             Guid.NewGuid().ToString("N"),
            Status = ApiUsageStatus.Started,
            CostStatus = ApiCostStatus.Unknown,
            StartedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        };
        db.VideoApiUsages.Add(usage);
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "API usage started: UsageId={UsageId}, VideoId={VideoId}, SceneId={SceneId}, Provider={Provider}, Operation={Operation}, Model={Model}, Attempt={Attempt}",
            usage.Id,
            usage.VideoId,
            usage.SceneId,
            usage.Provider,
            usage.Operation,
            usage.Model,
            usage.Attempt);
        return usage.Id;
    }

    public Task CompleteAsync(
        Guid usageId,
        ApiUsageCompletion completion,
        CancellationToken cancellationToken) =>
        FinishAsync(
            usageId,
            ApiUsageStatus.Completed,
            completion,
            null,
            null,
            cancellationToken);

    public Task FailAsync(
        Guid usageId,
        string? errorCode,
        string? errorMessage,
        ApiUsageCompletion? completion,
        CancellationToken cancellationToken) =>
        FinishAsync(
            usageId,
            ApiUsageStatus.Failed,
            completion,
            errorCode,
            errorMessage,
            cancellationToken);

    public async Task CancelAsync(
        Guid usageId,
        CancellationToken cancellationToken)
    {
        var usage = await db.VideoApiUsages
            .SingleOrDefaultAsync(x => x.Id == usageId, cancellationToken);
        if (usage is null ||
            usage.Status is ApiUsageStatus.Completed or ApiUsageStatus.Cancelled)
        {
            return;
        }

        usage.Status = ApiUsageStatus.Cancelled;
        usage.CompletedAt = DateTimeOffset.UtcNow;
        usage.UpdatedAt = usage.CompletedAt.Value;
        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "API usage cancelled: UsageId={UsageId}, Provider={Provider}, Operation={Operation}",
            usage.Id,
            usage.Provider,
            usage.Operation);
    }

    public async Task<VideoCostSummary> GetVideoSummaryAsync(
        Guid videoId,
        CancellationToken cancellationToken)
    {
        var usages = await db.VideoApiUsages
            .AsNoTracking()
            .Where(x => x.VideoId == videoId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
        if (usages.Count == 0)
        {
            return VideoCostSummary.Empty(videoId);
        }

        var providers = usages
            .GroupBy(x => x.Provider, StringComparer.OrdinalIgnoreCase)
            .OrderBy(group => group.Key)
            .Select(group => new ProviderCostSummary(
                group.Key,
                group.Sum(x => x.EstimatedCost ?? 0),
                group.Sum(x => x.MarginalCost ?? 0),
                group.Sum(x => x.AllocatedCost ?? 0),
                group.Sum(x => x.ReconciledCost ?? 0),
                group.Count(),
                group.Count(x => x.Status == ApiUsageStatus.Failed),
                group.Count(x => x.CostStatus == ApiCostStatus.Unknown),
                group
                    .GroupBy(x => x.Operation, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(operation => operation.Key)
                    .Select(operation => new OperationCostSummary(
                        operation.Key,
                        operation.Sum(x => x.EstimatedCost ?? 0),
                        operation.Sum(x => x.MarginalCost ?? 0),
                        operation.Sum(x => x.AllocatedCost ?? 0),
                        operation.Sum(x => x.ReconciledCost ?? 0),
                        operation.Count(),
                        operation.Count(x => x.Status == ApiUsageStatus.Failed),
                        operation.Count(
                            x => x.CostStatus == ApiCostStatus.Unknown)))
                    .ToArray()))
            .ToArray();
        var regenerations = usages
            .GroupBy(x => new
            {
                x.SceneId,
                Provider = x.Provider.ToUpperInvariant(),
                Operation = x.Operation.ToUpperInvariant()
            })
            .Sum(group => Math.Max(0, group.Count() - 1));
        var currency = usages
            .Select(x => x.Currency)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "USD";

        return new VideoCostSummary(
            videoId,
            usages.Sum(x => x.EstimatedCost ?? 0),
            usages.Sum(x => x.MarginalCost ?? 0),
            usages.Sum(x => x.AllocatedCost ?? 0),
            usages.Sum(x => x.ReconciledCost ?? 0),
            currency,
            usages.Count,
            usages.Count(x => x.Status == ApiUsageStatus.Failed),
            regenerations,
            usages.Count(x => x.CostStatus == ApiCostStatus.Unknown),
            providers);
    }

    private async Task FinishAsync(
        Guid usageId,
        ApiUsageStatus status,
        ApiUsageCompletion? completion,
        string? errorCode,
        string? errorMessage,
        CancellationToken cancellationToken)
    {
        var usage = await db.VideoApiUsages
            .SingleOrDefaultAsync(x => x.Id == usageId, cancellationToken);
        if (usage is null)
        {
            logger.LogWarning(
                "API usage completion ignored because UsageId={UsageId} was not found",
                usageId);
            return;
        }

        if (usage.Status is ApiUsageStatus.Completed or ApiUsageStatus.Cancelled)
        {
            return;
        }

        if (completion is not null)
        {
            Apply(usage, completion);
        }

        usage.Status = status;
        usage.ErrorCode = Limit(NullIfWhiteSpace(errorCode), 120);
        usage.ErrorMessage = Limit(NullIfWhiteSpace(errorMessage), 2_000);
        usage.CompletedAt = DateTimeOffset.UtcNow;
        usage.UpdatedAt = usage.CompletedAt.Value;

        var price = await FindPriceAsync(usage, cancellationToken);
        if (price is not null)
        {
            usage.PriceVersionId = price.Id;
            usage.Currency = price.Currency;
            var calculator = calculatorResolver.Resolve(usage.Provider);
            if (calculator is not null)
            {
                var result = calculator.Calculate(usage, price);
                usage.EstimatedCost = result.EstimatedCost;
                usage.MarginalCost = result.MarginalCost;
                usage.AllocatedCost = result.AllocatedCost;
                usage.CostStatus = result.EstimatedCost.HasValue
                    ? result.EstimatedCost.Value == 0
                        ? ApiCostStatus.NoCharge
                        : ApiCostStatus.Estimated
                    : ApiCostStatus.Unknown;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation(
            "API usage finished: UsageId={UsageId}, VideoId={VideoId}, Provider={Provider}, Operation={Operation}, Status={Status}, CostStatus={CostStatus}, EstimatedCost={EstimatedCost}, Currency={Currency}",
            usage.Id,
            usage.VideoId,
            usage.Provider,
            usage.Operation,
            usage.Status,
            usage.CostStatus,
            usage.EstimatedCost,
            usage.Currency);
    }

    private async Task<ApiPrice?> FindPriceAsync(
        VideoApiUsage usage,
        CancellationToken cancellationToken)
    {
        var candidates = await db.ApiPrices
            .AsNoTracking()
            .Where(price =>
                price.Provider == usage.Provider &&
                price.Operation == usage.Operation &&
                price.EffectiveFrom <= usage.StartedAt &&
                (price.EffectiveTo == null ||
                 price.EffectiveTo > usage.StartedAt))
            .ToListAsync(cancellationToken);

        return candidates
            .Where(price =>
                ModelMatches(usage.Provider, usage.Model, price.Model) &&
                (price.Resolution is null ||
                 string.Equals(
                     price.Resolution,
                     usage.Resolution,
                     StringComparison.OrdinalIgnoreCase)) &&
                (price.IncludesAudio is null ||
                     price.IncludesAudio == usage.IncludesAudio))
            .OrderByDescending(price =>
                string.Equals(
                    price.Model,
                    usage.Model,
                    StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(price => price.Resolution is not null)
            .ThenByDescending(price => price.IncludesAudio.HasValue)
            .ThenByDescending(price => price.EffectiveFrom)
            .FirstOrDefault();
    }

    private static bool ModelMatches(
        string provider,
        string usageModel,
        string priceModel)
    {
        if (string.Equals(
                usageModel,
                priceModel,
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!string.Equals(
                provider,
                ApiProviders.OpenAi,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var prefix = $"{priceModel}-";
        if (!usageModel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return DateOnly.TryParseExact(
            usageModel[prefix.Length..],
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out _);
    }

    private static void Apply(
        VideoApiUsage usage,
        ApiUsageCompletion completion)
    {
        usage.ProviderRequestId =
            Limit(NullIfWhiteSpace(completion.ProviderRequestId), 500);
        usage.ProviderTaskId =
            Limit(NullIfWhiteSpace(completion.ProviderTaskId), 500);
        usage.Model = NullIfWhiteSpace(completion.Model) ?? usage.Model;
        usage.ServiceTier =
            Limit(NullIfWhiteSpace(completion.ServiceTier), 80) ??
            usage.ServiceTier;
        usage.InputTokens = completion.InputTokens;
        usage.CachedInputTokens = completion.CachedInputTokens;
        usage.OutputTokens = completion.OutputTokens;
        usage.CreditsUsed = completion.CreditsUsed;
        usage.OverageUnits = completion.OverageUnits;
        usage.GeneratedSeconds = completion.GeneratedSeconds;
        usage.GeneratedItems = completion.GeneratedItems;
        usage.Resolution =
            Limit(NullIfWhiteSpace(completion.Resolution), 40) ??
            usage.Resolution;
        usage.IncludesAudio = completion.IncludesAudio ?? usage.IncludesAudio;
        usage.RawUsageJson = NormalizeJson(completion.RawUsageJson);
    }

    private static string? NormalizeJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        if (json.Length > 32_000)
        {
            return """{"truncated":true}""";
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return JsonSerializer.Serialize(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Limit(string? value, int maxLength) =>
        value is null || value.Length <= maxLength
            ? value
            : value[..maxLength];
}

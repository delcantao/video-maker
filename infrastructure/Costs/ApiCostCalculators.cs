using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.Costs;

public sealed class OpenAiCostCalculator : IApiCostCalculator
{
    public string Provider => ApiProviders.OpenAi;

    public ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price)
    {
        if (price.Unit.Equals("image", StringComparison.OrdinalIgnoreCase) ||
            price.Unit.Equals("item", StringComparison.OrdinalIgnoreCase))
        {
            if (!usage.GeneratedItems.HasValue || !price.UnitPrice.HasValue)
            {
                return ApiCostCalculation.Unknown;
            }

            var itemCost = Math.Max(0, usage.GeneratedItems.Value) *
                           price.UnitPrice.Value;
            return new ApiCostCalculation(itemCost, itemCost, itemCost);
        }

        if (!usage.InputTokens.HasValue &&
            !usage.CachedInputTokens.HasValue &&
            !usage.OutputTokens.HasValue)
        {
            return ApiCostCalculation.Unknown;
        }

        var cached = Math.Clamp(
            usage.CachedInputTokens ?? 0,
            0,
            usage.InputTokens ?? usage.CachedInputTokens ?? 0);
        var regularInput = Math.Max(0, (usage.InputTokens ?? 0) - cached);
        decimal total = 0;
        if (!TryAddPerMillion(
                regularInput,
                price.InputTokenPricePerMillion,
                ref total) ||
            !TryAddPerMillion(
                cached,
                price.CachedInputTokenPricePerMillion,
                ref total) ||
            !TryAddPerMillion(
                usage.OutputTokens ?? 0,
                price.OutputTokenPricePerMillion,
                ref total))
        {
            return ApiCostCalculation.Unknown;
        }

        return new ApiCostCalculation(total, total, total);
    }

    private static bool TryAddPerMillion(
        long quantity,
        decimal? price,
        ref decimal total)
    {
        if (quantity <= 0)
        {
            return true;
        }

        if (!price.HasValue)
        {
            return false;
        }

        total += quantity / 1_000_000m * price.Value;
        return true;
    }

}

public sealed class ElevenLabsCostCalculator : IApiCostCalculator
{
    public string Provider => ApiProviders.ElevenLabs;

    public ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price)
    {
        if (!usage.CreditsUsed.HasValue)
        {
            return ApiCostCalculation.Unknown;
        }

        var credits = Math.Max(0, usage.CreditsUsed.Value);
        decimal? allocated = null;
        if (price.SubscriptionPrice.HasValue &&
            price.IncludedUnits is > 0)
        {
            allocated = credits *
                        price.SubscriptionPrice.Value /
                        price.IncludedUnits.Value;
        }
        else if (price.UnitPrice.HasValue)
        {
            allocated = credits * price.UnitPrice.Value;
        }

        decimal? marginal;
        if (usage.OverageUnits.HasValue)
        {
            marginal = price.OverageUnitPrice.HasValue
                ? Math.Max(0, usage.OverageUnits.Value) *
                  price.OverageUnitPrice.Value
                : null;
        }
        else if (price.SubscriptionPrice.HasValue &&
                 price.IncludedUnits is > 0)
        {
            marginal = 0;
        }
        else
        {
            marginal = price.UnitPrice.HasValue
                ? credits * price.UnitPrice.Value
                : null;
        }

        var estimated = allocated ?? marginal;
        return estimated.HasValue
            ? new ApiCostCalculation(estimated, marginal, allocated)
            : ApiCostCalculation.Unknown;
    }
}

public sealed class GoogleTtsCostCalculator : IApiCostCalculator
{
    public string Provider => ApiProviders.GoogleTts;

    public ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price)
    {
        if (!usage.CreditsUsed.HasValue || !price.UnitPrice.HasValue)
        {
            return ApiCostCalculation.Unknown;
        }

        var cost = Math.Max(0, usage.CreditsUsed.Value) *
                   price.UnitPrice.Value;
        return new ApiCostCalculation(cost, cost, cost);
    }
}

public sealed class ViduCostCalculator : IApiCostCalculator
{
    public string Provider => ApiProviders.Vidu;

    public ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price)
    {
        if (!usage.CreditsUsed.HasValue || !price.UnitPrice.HasValue)
        {
            return ApiCostCalculation.Unknown;
        }

        var cost = Math.Max(0, usage.CreditsUsed.Value) *
                   price.UnitPrice.Value;
        return new ApiCostCalculation(cost, cost, cost);
    }
}

public sealed class GoogleVeoCostCalculator : IApiCostCalculator
{
    public string Provider => ApiProviders.GoogleVeo;

    public ApiCostCalculation Calculate(VideoApiUsage usage, ApiPrice price)
    {
        if (!usage.GeneratedSeconds.HasValue || !price.UnitPrice.HasValue)
        {
            return ApiCostCalculation.Unknown;
        }

        var items = Math.Max(1, usage.GeneratedItems ?? 1);
        var cost = Math.Max(0, usage.GeneratedSeconds.Value) *
                   items *
                   price.UnitPrice.Value;
        return new ApiCostCalculation(cost, cost, cost);
    }
}

public sealed class ApiCostCalculatorResolver(
    IEnumerable<IApiCostCalculator> calculators)
{
    private readonly IReadOnlyDictionary<string, IApiCostCalculator> _calculators =
        calculators.ToDictionary(
            calculator => calculator.Provider,
            StringComparer.OrdinalIgnoreCase);

    public IApiCostCalculator? Resolve(string provider) =>
        _calculators.GetValueOrDefault(provider);
}

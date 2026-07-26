using System.Net.Http.Headers;
using System.Text.Json;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.Costs;

public static class ProviderUsageCapture
{
    public static ApiUsageCompletion OpenAi(
        JsonElement root,
        HttpResponseMessage response,
        int? generatedItems = null)
    {
        var usage = root.TryGetProperty("usage", out var usageElement)
            ? usageElement
            : default;
        var cachedTokens = usage.ValueKind == JsonValueKind.Object &&
                           usage.TryGetProperty(
                               "input_tokens_details",
                               out var inputDetails)
            ? ReadLong(inputDetails, "cached_tokens")
            : null;
        return new ApiUsageCompletion
        {
            ProviderRequestId = Header(response.Headers, "x-request-id"),
            Model = ReadString(root, "model"),
            ServiceTier = ReadString(root, "service_tier"),
            InputTokens = ReadLong(usage, "input_tokens"),
            CachedInputTokens = cachedTokens,
            OutputTokens = ReadLong(usage, "output_tokens"),
            GeneratedItems = generatedItems,
            RawUsageJson = usage.ValueKind == JsonValueKind.Object
                ? usage.GetRawText()
                : null
        };
    }

    public static ApiUsageCompletion RequestOnly(HttpResponseMessage response) =>
        new()
        {
            ProviderRequestId =
                Header(response.Headers, "x-request-id") ??
                Header(response.Headers, "request-id")
        };

    public static string? Header(HttpHeaders headers, string name) =>
        headers.TryGetValues(name, out var values)
            ? values.FirstOrDefault()
            : null;

    public static long? ReadLong(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(name, out var property))
        {
            return null;
        }

        if (property.TryGetInt64(out var number))
        {
            return number;
        }

        return property.ValueKind == JsonValueKind.String &&
               long.TryParse(
                   property.GetString(),
                   System.Globalization.NumberStyles.Integer,
                   System.Globalization.CultureInfo.InvariantCulture,
                   out number)
            ? number
            : null;
    }

    public static decimal? ReadDecimal(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object ||
            !element.TryGetProperty(name, out var property))
        {
            return null;
        }

        if (property.TryGetDecimal(out var number))
        {
            return number;
        }

        return property.ValueKind == JsonValueKind.String &&
               decimal.TryParse(
                   property.GetString(),
                   System.Globalization.NumberStyles.Number,
                   System.Globalization.CultureInfo.InvariantCulture,
                   out number)
            ? number
            : null;
    }

    public static string? ReadString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object &&
        element.TryGetProperty(name, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;
}

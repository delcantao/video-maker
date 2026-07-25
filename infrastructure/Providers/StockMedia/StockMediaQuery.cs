using System.Text.RegularExpressions;

namespace VideoMaker.Infrastructure;

internal static partial class StockMediaQuery
{
    private static readonly HashSet<string> IgnoredWords = new(
        [
            "a", "an", "and", "the", "of", "for", "with", "in", "on",
            "educational", "visual", "clear", "composition", "natural", "motion",
            "stable", "camera", "lighting", "style", "text", "subtitles", "logos",
            "logo", "watermark", "no"
        ],
        StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string query)
    {
        var words = WordPattern()
            .Matches(query.ToLowerInvariant())
            .Select(match => match.Value)
            .Where(word => word.Length > 1 && !IgnoredWords.Contains(word))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12);
        var normalized = string.Join(' ', words);
        return normalized.Length <= 100
            ? normalized
            : normalized[..100].TrimEnd();
    }

    public static string NormalizeOrientation(string? orientation) =>
        orientation?.Trim().ToLowerInvariant() switch
        {
            "9:16" or "vertical" or "portrait" => "vertical",
            "16:9" or "horizontal" or "landscape" => "horizontal",
            _ => "any"
        };

    public static double TargetRatio(string? orientation) =>
        NormalizeOrientation(orientation) == "vertical" ? 9d / 16d : 16d / 9d;

    [GeneratedRegex(@"[\p{L}\p{N}]+(?:-[\p{L}\p{N}]+)?")]
    private static partial Regex WordPattern();
}

using System.Text.RegularExpressions;

namespace VideoMaker.Infrastructure;

public sealed record LongFormProjectPlan(
    int WordCount,
    int DesiredDurationSeconds,
    int TargetSceneCount);

public static partial class LongFormProjectPlanner
{
    public static LongFormProjectPlan Create(
        string narration,
        LongFormGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(narration))
        {
            throw new InvalidOperationException(
                "O roteiro longo precisa ter conteúdo antes do planejamento das cenas.");
        }

        var wordCount = WordSeparator()
            .Split(narration.Trim())
            .Count(word => word.Length > 0);
        var estimatedDuration = Math.Max(
            options.MinSceneDurationSeconds,
            checked((int)Math.Ceiling(
                wordCount / (double)options.EstimatedWordsPerMinute * 60d)));
        var minimumSceneCount = Math.Max(
            1,
            (int)Math.Ceiling(
                estimatedDuration /
                (double)options.MaxSceneDurationSeconds));
        var maximumSceneCount = Math.Max(
            minimumSceneCount,
            estimatedDuration / options.MinSceneDurationSeconds);
        var preferredSceneCount = Math.Max(
            1,
            (int)Math.Round(
                estimatedDuration /
                (double)options.PreferredSceneDurationSeconds));
        var targetSceneCount = Math.Clamp(
            preferredSceneCount,
            minimumSceneCount,
            maximumSceneCount);

        return new LongFormProjectPlan(
            wordCount,
            estimatedDuration,
            targetSceneCount);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WordSeparator();
}

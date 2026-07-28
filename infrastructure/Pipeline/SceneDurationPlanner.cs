using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

internal static class SceneDurationPlanner
{
    public static int ClampDesiredDuration(
        int desiredDurationSeconds,
        int targetSceneCount,
        int minSceneDurationSeconds,
        int maxSceneDurationSeconds)
    {
        var (minimumTotal, maximumTotal) = GetTotalRange(
            targetSceneCount,
            minSceneDurationSeconds,
            maxSceneDurationSeconds);
        return (int)Math.Clamp(
            (long)desiredDurationSeconds,
            minimumTotal,
            maximumTotal);
    }

    public static (int Minimum, int Maximum) GetTotalDurationRange(
        int targetSceneCount,
        int minSceneDurationSeconds,
        int maxSceneDurationSeconds)
    {
        var (minimum, maximum) = GetTotalRange(
            targetSceneCount,
            minSceneDurationSeconds,
            maxSceneDurationSeconds);
        if (minimum > int.MaxValue || maximum > int.MaxValue)
        {
            throw new ProviderException(
                "A duração total configurada para as cenas é muito grande.");
        }

        return ((int)minimum, (int)maximum);
    }

    public static IReadOnlyList<int> Create(SceneGenerationRequest request)
    {
        Validate(request);

        var durations = Enumerable
            .Repeat(request.MinSceneDurationSeconds, request.TargetSceneCount)
            .ToArray();
        var remaining = request.DesiredDurationSeconds - durations.Sum();

        for (var index = 0; remaining > 0; index = (index + 1) % durations.Length)
        {
            if (durations[index] >= request.MaxSceneDurationSeconds)
            {
                continue;
            }

            durations[index]++;
            remaining--;
        }

        return durations;
    }

    public static void Validate(SceneGenerationRequest request)
    {
        var (minimumTotal, maximumTotal) = GetTotalRange(
            request.TargetSceneCount,
            request.MinSceneDurationSeconds,
            request.MaxSceneDurationSeconds);
        if (request.DesiredDurationSeconds < minimumTotal ||
            request.DesiredDurationSeconds > maximumTotal)
        {
            throw new ProviderException(
                $"A duração total deve ficar entre {minimumTotal} e {maximumTotal} segundos " +
                $"para {request.TargetSceneCount} cenas.");
        }
    }

    private static (long Minimum, long Maximum) GetTotalRange(
        int targetSceneCount,
        int minSceneDurationSeconds,
        int maxSceneDurationSeconds)
    {
        if (targetSceneCount <= 0)
        {
            throw new ProviderException(
                "A quantidade de cenas deve ser maior que zero.");
        }

        if (minSceneDurationSeconds <= 0 ||
            maxSceneDurationSeconds < minSceneDurationSeconds)
        {
            throw new ProviderException(
                "Os limites de duração das cenas são inválidos.");
        }

        return (
            (long)targetSceneCount * minSceneDurationSeconds,
            (long)targetSceneCount * maxSceneDurationSeconds);
    }
}

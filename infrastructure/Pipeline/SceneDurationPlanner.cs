using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

internal static class SceneDurationPlanner
{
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
        if (request.TargetSceneCount <= 0)
        {
            throw new ProviderException("A quantidade de cenas deve ser maior que zero.");
        }

        if (request.MinSceneDurationSeconds <= 0 ||
            request.MaxSceneDurationSeconds < request.MinSceneDurationSeconds)
        {
            throw new ProviderException("Os limites de duração das cenas são inválidos.");
        }

        var minimumTotal =
            (long)request.TargetSceneCount * request.MinSceneDurationSeconds;
        var maximumTotal =
            (long)request.TargetSceneCount * request.MaxSceneDurationSeconds;
        if (request.DesiredDurationSeconds < minimumTotal ||
            request.DesiredDurationSeconds > maximumTotal)
        {
            throw new ProviderException(
                $"A duração total deve ficar entre {minimumTotal} e {maximumTotal} segundos " +
                $"para {request.TargetSceneCount} cenas.");
        }
    }
}

namespace VideoMaker.Domain;

public static class RenderReadiness
{
    public const double DurationToleranceSeconds = 1.5;

    public static bool NeedsDurationReview(Scene scene) =>
        scene.AudioDurationSeconds is not null &&
        scene.VideoDurationSeconds is not null &&
        scene.AudioDurationSeconds.Value -
        scene.VideoDurationSeconds.Value >
        DurationToleranceSeconds;

    public static string DurationReviewMessage(Scene scene)
    {
        if (scene.AudioDurationSeconds is null ||
            scene.VideoDurationSeconds is null)
        {
            return "Revise a duração da narração e do visual antes de renderizar.";
        }

        var culture = System.Globalization.CultureInfo.InvariantCulture;
        var audio = scene.AudioDurationSeconds.Value.ToString("0.0", culture);
        var video = scene.VideoDurationSeconds.Value.ToString("0.0", culture);
        return $"A narração dura {audio}s, mas o vídeo dura {video}s. " +
               "Gere outro visual para buscar uma duração compatível sem " +
               "refazer o áudio. Encurte a narração somente se não houver " +
               "outro visual disponível.";
    }

    public static string? FindIssue(
        IReadOnlyCollection<Scene> scenes,
        bool requireSubtitles)
    {
        if (scenes.Count == 0)
        {
            return "O projeto ainda não possui cenas.";
        }

        foreach (var scene in scenes.OrderBy(scene => scene.Order))
        {
            if (scene.Status == SceneStatus.NeedsReview)
            {
                return $"A cena {scene.Order} precisa de ajuste. " +
                       DurationReviewMessage(scene);
            }

            if (scene.Status == SceneStatus.Failed)
            {
                return string.IsNullOrWhiteSpace(scene.ErrorMessage)
                    ? $"A cena {scene.Order} falhou e precisa ser regenerada."
                    : $"A cena {scene.Order} falhou: {scene.ErrorMessage}";
            }

            if (!scene.Assets.Any(asset => asset.Type == AssetType.Audio))
            {
                return $"Gere novamente a narração da cena {scene.Order}.";
            }

            if (requireSubtitles &&
                !scene.Assets.Any(asset => asset.Type == AssetType.Subtitle))
            {
                return $"Gere novamente a narração da cena {scene.Order} para criar a legenda.";
            }

            if (!scene.Assets.Any(
                    asset => asset.Type is AssetType.Image or AssetType.Video))
            {
                return $"Gere novamente o visual da cena {scene.Order}.";
            }
        }

        return null;
    }
}

namespace VideoMaker.Domain;

public static class RenderReadiness
{
    public static string? FindIssue(IReadOnlyCollection<Scene> scenes)
    {
        if (scenes.Count == 0)
        {
            return "O projeto ainda não possui cenas.";
        }

        foreach (var scene in scenes.OrderBy(scene => scene.Order))
        {
            if (scene.Status == SceneStatus.NeedsReview)
            {
                return $"A cena {scene.Order} precisa de revisão.";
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

            if (!scene.Assets.Any(asset => asset.Type == AssetType.Subtitle))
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

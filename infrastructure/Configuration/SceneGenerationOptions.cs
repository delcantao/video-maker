namespace VideoMaker.Infrastructure;

public sealed class SceneGenerationOptions
{
    public const string SectionName = "SceneGeneration";

    public int DesiredProjectDurationSeconds { get; set; } = 60;
    public int TargetSceneCount { get; set; } = 10;
    public int MinSceneDurationSeconds { get; set; } = 5;
    public int MaxSceneDurationSeconds { get; set; } = 8;
}

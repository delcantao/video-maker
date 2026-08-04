using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class LongFormProjectPlannerTests
{
    [Fact]
    public void DerivesDurationAndSceneCountFromNarrationLength()
    {
        var options = new LongFormGenerationOptions();
        var narration = Words(330);

        var plan = LongFormProjectPlanner.Create(narration, options);

        Assert.Equal(330, plan.WordCount);
        Assert.Equal(120, plan.DesiredDurationSeconds);
        Assert.Equal(12, plan.TargetSceneCount);
        Assert.InRange(
            plan.DesiredDurationSeconds,
            plan.TargetSceneCount * options.MinSceneDurationSeconds,
            plan.TargetSceneCount * options.MaxSceneDurationSeconds);
    }

    [Fact]
    public void LongerModelResponseCreatesLongerPlanWithoutFixedCeiling()
    {
        var options = new LongFormGenerationOptions();

        var shorter = LongFormProjectPlanner.Create(Words(330), options);
        var longer = LongFormProjectPlanner.Create(Words(990), options);

        Assert.Equal(360, longer.DesiredDurationSeconds);
        Assert.Equal(36, longer.TargetSceneCount);
        Assert.True(longer.DesiredDurationSeconds > shorter.DesiredDurationSeconds);
        Assert.True(longer.TargetSceneCount > shorter.TargetSceneCount);
    }

    private static string Words(int count) =>
        string.Join(' ', Enumerable.Range(1, count).Select(index => $"palavra{index}"));
}

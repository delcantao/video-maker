namespace VideoMaker.Infrastructure;

public sealed class ScriptGenerationOptions
{
    public const string SectionName = "ScriptGeneration";

    public int WordsPerMinute { get; set; } = 165;
}

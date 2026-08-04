namespace VideoMaker.Infrastructure;

public sealed class LongFormGenerationOptions
{
    public const string SectionName = "LongFormGeneration";

    public bool Enabled { get; set; } = true;
    public string TextModel { get; set; } = "gpt-5.6-sol";
    public int RequestTimeoutMinutes { get; set; } = 15;
    public int EstimatedWordsPerMinute { get; set; } = 165;
    public int MinSceneDurationSeconds { get; set; } = 8;
    public int PreferredSceneDurationSeconds { get; set; } = 10;
    public int MaxSceneDurationSeconds { get; set; } = 12;
    public int StockMediaTargetPercent { get; set; } = 75;
}

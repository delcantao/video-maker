using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ManualContentIdeasOptions
{
    public const string SectionName = "ManualContentIdeas";

    public bool Enabled { get; set; } = true;
    public ContentPriority DefaultPriority { get; set; } =
        ContentPriority.Normal;
    public double DuplicateSimilarityThreshold { get; set; } = 0.90;
    public bool AutoApprove { get; set; } = true;
    public string Provider { get; set; } = "OpenAI";
    public string Model { get; set; } = "gpt-5-nano";
}

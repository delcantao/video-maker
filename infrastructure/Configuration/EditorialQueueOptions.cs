using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class EditorialQueueOptions
{
    public const string SectionName = "EditorialQueue";

    public bool Enabled { get; set; }
    public bool AutoPublish { get; set; } = true;
    public int PollIntervalMinutes { get; set; } = 15;
    public int PipelinePollIntervalSeconds { get; set; } = 5;
    public int MaxPublicationsPerDay { get; set; } = 6;
    public int MaxQuestionsPerBatch { get; set; } = 50;
    public ProjectKind DefaultKind { get; set; } = ProjectKind.Standard;
}

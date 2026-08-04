namespace VideoMaker.Infrastructure;

public sealed class AiVideoGenerationOptions
{
    public const string SectionName = "AiVideoGeneration";

    public bool Enabled { get; set; }
    public string Provider { get; set; } = "ViduQ2";
    public string Model { get; set; } = "viduq2";
    public string ImageToVideoModel { get; set; } = "viduq2-turbo";
    public string ApiKey { get; set; } = "";
    public string GoogleProjectId { get; set; } = "";
    public string Location { get; set; } = "us-central1";
    public string AspectRatio { get; set; } = "16:9";
    public string Resolution { get; set; } = "720p";
    public int MaxVideosPerProject { get; set; } = 2;
    public bool GenerateAudio { get; set; }
    public int PollIntervalSeconds { get; set; } = 10;
    public int TimeoutMinutes { get; set; } = 15;
    public long MaxDownloadBytes { get; set; } = 262_144_000;

    public string SelectedImageToVideoModel =>
        string.Equals(
            Provider,
            "GoogleVeo",
            StringComparison.OrdinalIgnoreCase)
            ? Model
            : ImageToVideoModel;
}

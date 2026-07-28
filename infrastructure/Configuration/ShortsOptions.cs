namespace VideoMaker.Infrastructure;

public sealed class ShortsOptions
{
    public const string SectionName = "Shorts";

    public bool Enabled { get; set; }
    public bool AutoPublish { get; set; } = true;
    public int PollIntervalMinutes { get; set; } = 15;
    public int PipelinePollIntervalSeconds { get; set; } = 5;
    public int MaxVideosPerDay { get; set; } = 6;
    public double SimilarityThreshold { get; set; } = 0.90;
    public int MinimumLikes { get; set; }
    public int MinimumCommentLength { get; set; } = 12;
    public string RequiredHashtag { get; set; } = "#InaêResponde";
    public int MaxCommentPagesPerImport { get; set; } = 5;
    public int DesiredDurationSeconds { get; set; } = 45;
    public int TargetSceneCount { get; set; } = 6;
    public int MinSceneDurationSeconds { get; set; } = 5;
    public int MaxSceneDurationSeconds { get; set; } = 9;
    public int Width { get; set; } = 1080;
    public int Height { get; set; } = 1920;
    public bool BurnSubtitles { get; set; }
    public string AspectRatio { get; set; } = "9:16";
    public string Language { get; set; } = "pt-BR";
    public string TextModel { get; set; } = "gpt-5-nano";
    public string VoiceModel { get; set; } = "eleven_v3";
    public string VideoModel { get; set; } = "stock-video";
    public List<string> BlockedTerms { get; set; } =
    [
        "porra",
        "caralho",
        "merda",
        "puta"
    ];
    public EmbeddingOptions Embedding { get; set; } = new();
}

public sealed class EmbeddingOptions
{
    public string Provider { get; set; } = "OpenAI";
    public string Model { get; set; } = "text-embedding-3-small";
    public string ApiKey { get; set; } = "";
    public int Dimensions { get; set; } = 512;
    public decimal InputPricePerMillion { get; set; } = 0.02m;
}

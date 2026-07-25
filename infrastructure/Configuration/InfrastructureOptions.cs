namespace VideoMaker.Infrastructure;

public sealed class AssetStorageOptions
{
    public const string SectionName = "AssetStorage";
    public string RootPath { get; set; } = "data/assets";
}

public sealed class FfmpegOptions
{
    public const string SectionName = "Ffmpeg";
    public string ExecutablePath { get; set; } = "ffmpeg";
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
}

public sealed class WorkerOptions
{
    public const string SectionName = "Worker";
    public int PollIntervalMilliseconds { get; set; } = 1_000;
    public int MaxConcurrentTextJobs { get; set; } = 2;
    public int MaxConcurrentSpeechJobs { get; set; } = 2;
    public int MaxConcurrentVideoJobs { get; set; } = 1;
    public int MaxAttempts { get; set; } = 3;
}

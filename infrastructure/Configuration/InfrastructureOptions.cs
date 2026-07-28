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
    public FfmpegTransitionOptions Transition { get; set; } = new();
    public FfmpegImageMotionOptions ImageMotion { get; set; } = new();
    public FfmpegShortsIntroOptions ShortsIntro { get; set; } = new();
    public FfmpegBackgroundMusicOptions BackgroundMusic { get; set; } = new();
}

public sealed class FfmpegTransitionOptions
{
    public bool Enabled { get; set; } = true;
    public string Type { get; set; } = "fade";
    public double DurationSeconds { get; set; } = 0.25;
}

public sealed class FfmpegImageMotionOptions
{
    public bool Enabled { get; set; } = true;
    public double ZoomPercent { get; set; } = 4;
}

public sealed class FfmpegShortsIntroOptions
{
    public bool Enabled { get; set; } = true;
    public string FilePath { get; set; } = "video/shorts/intro-2s.mp4";
    public string Text { get; set; } = "Inaê Responde";
    public double DurationSeconds { get; set; } = 2;
    public double TextStartSeconds { get; set; } = 0.1;
    public double TextFadeInSeconds { get; set; } = 0.3;
    public double TextFadeOutSeconds { get; set; } = 0.25;
    public double AudioVolume { get; set; } = 0.8;
}

public sealed class FfmpegBackgroundMusicOptions
{
    public bool Enabled { get; set; } = true;
    public string Source { get; set; } = "GeneratedAmbient";
    public string FilePath { get; set; } = "";
    public List<string> Playlist { get; set; } = [];
    public double Volume { get; set; } = 0.12;
    public bool DuckingEnabled { get; set; } = true;
}

public sealed class WorkerOptions
{
    public const string SectionName = "Worker";
    public int PollIntervalMilliseconds { get; set; } = 1_000;
    public int MaxConcurrentTextJobs { get; set; } = 2;
    public int MaxConcurrentSpeechJobs { get; set; } = 2;
    public int MaxConcurrentVideoJobs { get; set; } = 1;
    public int MaxAttempts { get; set; } = 3;
    public int AbandonedJobTimeoutMinutes { get; set; } = 30;
    public int AbandonedJobRecoveryIntervalSeconds { get; set; } = 60;
}

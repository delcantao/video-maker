namespace VideoMaker.Infrastructure;

public sealed class StockMediaOptions
{
    public const string SectionName = "StockMedia";

    public bool Enabled { get; set; } = true;
    public string Mode { get; set; } = "Fake";
    public bool DownloadAssets { get; set; } = true;
    public string PreferredMediaType { get; set; } = "Video";
    public bool FallbackToImage { get; set; } = true;
    public int CacheMinutes { get; set; } = 1_440;
    public long MaxDownloadBytes { get; set; } = 100 * 1024 * 1024;
    public int MinimumWidth { get; set; } = 1_280;
    public int MinimumHeight { get; set; } = 720;
    public StockMediaImageFallbackAnimationOptions ImageFallbackAnimation
    {
        get;
        set;
    } = new();
    public List<StockMediaProviderRegistrationOptions> Providers { get; set; } =
    [
        new() { Name = "Pexels", Priority = 1 },
        new() { Name = "Pixabay", Priority = 2 }
    ];
}

public sealed class StockMediaImageFallbackAnimationOptions
{
    public bool Enabled { get; set; } = true;
    public string Provider { get; set; } = "ViduQ2";
}

public sealed class StockMediaProviderRegistrationOptions
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
}

public sealed class PexelsOptions
{
    public const string SectionName = "Pexels";

    public bool Enabled { get; set; } = true;
    public string ApiKey { get; set; } = "";
    public string BaseUrl { get; set; } = "https://api.pexels.com";
}

public sealed class PixabayOptions
{
    public const string SectionName = "Pixabay";

    public bool Enabled { get; set; } = true;
    public string ApiKey { get; set; } = "";
    public string BaseUrl { get; set; } = "https://pixabay.com/api";
}

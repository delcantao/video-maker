namespace VideoMaker.Infrastructure;

public sealed class YouTubeOptions
{
    public const string SectionName = "YouTube";

    public bool Enabled { get; set; } = true;
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";
    public string RedirectUri { get; set; } =
        "http://localhost:8080/youtube/oauth/callback";
    public string PrivacyStatus { get; set; } = "public";
    public bool ContainsSyntheticMedia { get; set; } = true;
    public string CategoryId { get; set; } = "27";
}

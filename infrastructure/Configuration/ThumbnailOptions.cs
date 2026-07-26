namespace VideoMaker.Infrastructure;

public sealed class ThumbnailOptions
{
    public const string SectionName = "Thumbnail";

    public bool Enabled { get; set; } = true;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public int InstagramWidth { get; set; } = 1080;
    public int InstagramHeight { get; set; } = 1350;
    public int InstagramGenerationWidth { get; set; } = 1088;
    public int InstagramGenerationHeight { get; set; } = 1360;
    public string FontPath { get; set; } =
        "fonts/bebas-neue/BebasNeue-Regular.ttf";
    public int SafeMarginHorizontal { get; set; } = 96;
    public int SafeMarginVertical { get; set; } = 64;
    public int InstagramSafeMarginHorizontal { get; set; } = 84;
    public int InstagramSafeMarginVertical { get; set; } = 112;
    public int MaxLines { get; set; } = 4;
    public float MaxFontSize { get; set; } = 126;
    public float MinFontSize { get; set; } = 48;
    public string TextColor { get; set; } = "#FFFFFF";
    public string HighlightColor { get; set; } = "#FFD54A";
    public string OutlineColor { get; set; } = "#090A0F";
    public ThumbnailTextOptions Text { get; set; } = new();
    public ThumbnailBackgroundOptions Background { get; set; } = new();

    public ThumbnailCanvas YouTubeCanvas() => new(
        Width,
        Height,
        SafeMarginHorizontal,
        SafeMarginVertical,
        MaxFontSize,
        MinFontSize);

    public ThumbnailCanvas InstagramCanvas() => new(
        InstagramWidth,
        InstagramHeight,
        InstagramSafeMarginHorizontal,
        InstagramSafeMarginVertical,
        MaxFontSize,
        MinFontSize);
}

public sealed record ThumbnailCanvas(
    int Width,
    int Height,
    int SafeMarginHorizontal,
    int SafeMarginVertical,
    float MaxFontSize,
    float MinFontSize);

public sealed class ThumbnailTextOptions
{
    public string Provider { get; set; } = "OpenAI";
    public string Model { get; set; } = "gpt-5-nano";
    public string ApiKey { get; set; } = "";
}

public sealed class ThumbnailBackgroundOptions
{
    public string Provider { get; set; } = "OpenAI";
    public string Model { get; set; } = "gpt-image-2";
    public string ApiKey { get; set; } = "";
    public string Quality { get; set; } = "medium";
}

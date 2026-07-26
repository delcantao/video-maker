namespace VideoMaker.Infrastructure;

public sealed class ThumbnailOptions
{
    public const string SectionName = "Thumbnail";

    public bool Enabled { get; set; } = true;
    public int Width { get; set; } = 1280;
    public int Height { get; set; } = 720;
    public string FontPath { get; set; } =
        "fonts/bebas-neue/BebasNeue-Regular.ttf";
    public int SafeMarginHorizontal { get; set; } = 96;
    public int SafeMarginVertical { get; set; } = 64;
    public int MaxLines { get; set; } = 4;
    public float MaxFontSize { get; set; } = 126;
    public float MinFontSize { get; set; } = 48;
    public string TextColor { get; set; } = "#FFFFFF";
    public string HighlightColor { get; set; } = "#FFD54A";
    public string OutlineColor { get; set; } = "#090A0F";
    public ThumbnailBackgroundOptions Background { get; set; } = new();
}

public sealed class ThumbnailBackgroundOptions
{
    public string Provider { get; set; } = "OpenAI";
    public string Model { get; set; } = "gpt-image-2";
    public string ApiKey { get; set; } = "";
    public string Quality { get; set; } = "medium";
}

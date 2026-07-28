namespace VideoMaker.Infrastructure;

public sealed class AiProviderOptions
{
    public const string SectionName = "AiProviders";
    public TextProviderOptions Text { get; set; } = new();
    public SpeechProviderOptions Speech { get; set; } = new();
    public VideoProviderOptions Video { get; set; } = new();
    public ImageProviderOptions Image { get; set; } = new();
    public FakeProviderOptions Fake { get; set; } = new();
}

public sealed class TextProviderOptions
{
    public string Provider { get; set; } = "Fake";
    public string Model { get; set; } = "gpt-5.6";
    public string ApiKey { get; set; } = "";
}

public sealed class SpeechProviderOptions
{
    public string Provider { get; set; } = "Fake";
    public string Model { get; set; } = "eleven_v3";
    public string ApiKey { get; set; } = "";
    public string VoiceId { get; set; } = "";
    public string LanguageCode { get; set; } = "pt";
    public string OutputFormat { get; set; } = "mp3_44100_128";
    public double Stability { get; set; } = 0.55;
    public double SimilarityBoost { get; set; } = 0.8;
    public double Style { get; set; } = 0.2;
    public bool SpeakerBoost { get; set; } = true;
    public double Speed { get; set; } = 1.08;
}

public sealed class VideoProviderOptions
{
    public string Provider { get; set; } = "Fake";
    public string Model { get; set; } = "veo-3.1-generate-001";
    public string ApiKey { get; set; } = "";
    public string ImageToVideoModel { get; set; } = "viduq2-turbo";
    public string GoogleProjectId { get; set; } = "";
    public string Location { get; set; } = "us-central1";
    public string AspectRatio { get; set; } = "16:9";
    public string Resolution { get; set; } = "1080p";
    public bool GenerateAudio { get; set; }
    public int PollIntervalSeconds { get; set; } = 10;
    public int TimeoutMinutes { get; set; } = 15;
    public long MaxDownloadBytes { get; set; } = 262_144_000;
}

public sealed class ImageProviderOptions
{
    public string Provider { get; set; } = "Fake";
}

public sealed class FakeProviderOptions
{
    public int DelayMilliseconds { get; set; } = 500;
}

public sealed record ProviderDiagnostics(
    string Text,
    string Speech,
    string Video,
    string Image)
{
    public static ProviderDiagnostics From(AiProviderOptions options) => new(
        Describe(options.Text.Provider, options.Text.Model, "fake-text"),
        Describe(options.Speech.Provider, options.Speech.Model, "fake-speech"),
        DescribeVisual(options.Video.Provider, options.Video.Model, "fake-video"),
        DescribeVisual(options.Image.Provider, "", "fake-image"));

    private static string Describe(string provider, string realModel, string fakeModel) =>
        provider.Equals("Fake", StringComparison.OrdinalIgnoreCase)
            ? $"Fake / {fakeModel}"
            : $"{provider} / {realModel}";

    private static string DescribeVisual(
        string provider,
        string realModel,
        string fakeModel) =>
        provider.Equals("StockMedia", StringComparison.OrdinalIgnoreCase)
            ? "StockMedia / Pexels → Pixabay"
            : Describe(provider, realModel, fakeModel);
}

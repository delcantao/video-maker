using System.Security.Cryptography;
using System.Text;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Gif;
using SixLabors.ImageSharp.PixelFormats;

namespace VideoMaker.Infrastructure;

internal static class PlaceholderMedia
{
    public static async Task CreateImageAsync(
        string path,
        string prompt,
        CancellationToken cancellationToken)
    {
        var imageBytes = await CreateImageBytesAsync(
            prompt,
            960,
            540,
            cancellationToken);
        await File.WriteAllBytesAsync(path, imageBytes, cancellationToken);
    }

    public static async Task<byte[]> CreateImageBytesAsync(
        string prompt,
        int width,
        int height,
        CancellationToken cancellationToken)
    {
        var palette = CreatePalette(prompt);

        using var image = new Image<Rgba32>(width, height);
        PaintFrame(image, palette, 0);
        await using var output = new MemoryStream();
        await image.SaveAsPngAsync(output, cancellationToken);
        return output.ToArray();
    }

    public static async Task CreateAnimatedGifAsync(
        string path,
        string prompt,
        CancellationToken cancellationToken)
    {
        const int width = 640;
        const int height = 360;
        const int frameCount = 12;
        var palette = CreatePalette(prompt);

        using var gif = new Image<Rgba32>(width, height);
        PaintFrame(gif, palette, 0);
        gif.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = 8;

        for (var frameIndex = 1; frameIndex < frameCount; frameIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var frame = new Image<Rgba32>(width, height);
            PaintFrame(frame, palette, frameIndex);
            frame.Frames.RootFrame.Metadata.GetGifMetadata().FrameDelay = 8;
            gif.Frames.AddFrame(frame.Frames.RootFrame);
        }

        gif.Metadata.GetGifMetadata().RepeatCount = 0;
        await gif.SaveAsGifAsync(path, cancellationToken);
    }

    private static void PaintFrame(
        Image<Rgba32> image,
        (Rgba32 Start, Rgba32 End, Rgba32 Accent) palette,
        int frameIndex)
    {
        var width = image.Width;
        var height = image.Height;
        var movingCenter = (int)(width * (0.15 + (frameIndex % 12) / 15d));

        image.ProcessPixelRows(accessor =>
        {
            for (var y = 0; y < height; y++)
            {
                var row = accessor.GetRowSpan(y);
                for (var x = 0; x < width; x++)
                {
                    var mix = (x / (double)width * 0.72) + (y / (double)height * 0.28);
                    var pixel = Lerp(palette.Start, palette.End, mix);

                    var dx = x - movingCenter;
                    var dy = y - (height / 2);
                    if ((dx * dx) + (dy * dy) < (height / 5) * (height / 5))
                    {
                        pixel = Lerp(pixel, palette.Accent, 0.72);
                    }

                    if (Math.Abs(y - (height * 0.72)) < 3 ||
                        Math.Abs(y - (height * 0.78)) < 2)
                    {
                        pixel = Lerp(pixel, palette.Accent, 0.58);
                    }

                    row[x] = pixel;
                }
            }
        });
    }

    private static (Rgba32 Start, Rgba32 End, Rgba32 Accent) CreatePalette(string prompt)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(prompt));
        var start = new Rgba32((byte)(20 + hash[0] % 35), (byte)(17 + hash[1] % 28), (byte)(45 + hash[2] % 60));
        var end = new Rgba32((byte)(12 + hash[3] % 25), (byte)(50 + hash[4] % 70), (byte)(75 + hash[5] % 80));
        var accent = new Rgba32((byte)(125 + hash[6] % 100), (byte)(105 + hash[7] % 120), (byte)(185 + hash[8] % 70));
        return (start, end, accent);
    }

    private static Rgba32 Lerp(Rgba32 from, Rgba32 to, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return new Rgba32(
            (byte)(from.R + ((to.R - from.R) * amount)),
            (byte)(from.G + ((to.G - from.G) * amount)),
            (byte)(from.B + ((to.B - from.B) * amount)),
            255);
    }
}

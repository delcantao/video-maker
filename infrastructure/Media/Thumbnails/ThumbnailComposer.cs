using System.Globalization;
using System.Text;
using SixLabors.Fonts;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Drawing.Processing;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ThumbnailComposer(ThumbnailOptions options)
{
    private static readonly PointF[] OutlineOffsets =
    [
        new(-4, 0),
        new(4, 0),
        new(0, -4),
        new(0, 4),
        new(-3, -3),
        new(3, -3),
        new(-3, 3),
        new(3, 3)
    ];

    public async Task ComposeAsync(
        byte[] backgroundBytes,
        string question,
        IReadOnlyList<string> highlightedWords,
        string outputPath,
        CancellationToken cancellationToken) =>
        await ComposeAsync(
            backgroundBytes,
            question,
            highlightedWords,
            outputPath,
            options.YouTubeCanvas(),
            cancellationToken);

    public async Task ComposeAsync(
        byte[] backgroundBytes,
        string question,
        IReadOnlyList<string> highlightedWords,
        string outputPath,
        ThumbnailCanvas canvas,
        CancellationToken cancellationToken)
    {
        using var image = Image.Load<Rgba32>(backgroundBytes);
        image.Mutate(context => context.Resize(new ResizeOptions
        {
            Size = new Size(canvas.Width, canvas.Height),
            Mode = ResizeMode.Crop,
            Position = AnchorPositionMode.Center
        }));

        var fontFamily = LoadFontFamily();
        var text = NormalizeQuestion(question).ToUpperInvariant();
        var layout = CreateLayout(fontFamily, text, canvas);
        var highlightTokens = CreateHighlightTokens(highlightedWords);
        var textColor = ParseColor(options.TextColor, nameof(options.TextColor));
        var highlightColor = ParseColor(
            options.HighlightColor,
            nameof(options.HighlightColor));
        var outlineColor = ParseColor(
            options.OutlineColor,
            nameof(options.OutlineColor));

        var panelPadding = 34f;
        var panelTop = Math.Max(
            canvas.SafeMarginVertical,
            layout.Top - panelPadding);
        var panelBottom = Math.Min(
            canvas.Height - canvas.SafeMarginVertical,
            layout.Top + layout.TotalHeight + panelPadding);

        image.Mutate(context =>
        {
            context.Fill(
                new Color(new Rgba32(0, 0, 0, 54)),
                new RectangleF(
                    canvas.SafeMarginHorizontal / 2f,
                    panelTop,
                    canvas.Width - canvas.SafeMarginHorizontal,
                    panelBottom - panelTop));

            for (var lineIndex = 0; lineIndex < layout.Lines.Count; lineIndex++)
            {
                var line = layout.Lines[lineIndex];
                var y = layout.Top + (lineIndex * layout.LineHeight);
                var x = (canvas.Width - line.Width) / 2f;
                foreach (var token in line.Tokens)
                {
                    var fillColor = highlightTokens.Contains(NormalizeToken(token.Text))
                        ? highlightColor
                        : textColor;
                    var location = new PointF(x, y);
                    context.DrawText(
                        token.Text,
                        layout.Font,
                        new Color(new Rgba32(0, 0, 0, 180)),
                        new PointF(x + 7, y + 8));
                    foreach (var offset in OutlineOffsets)
                    {
                        context.DrawText(
                            token.Text,
                            layout.Font,
                            outlineColor,
                            new PointF(x + offset.X, y + offset.Y));
                    }

                    context.DrawText(
                        token.Text,
                        layout.Font,
                        fillColor,
                        location);
                    x += token.Width;
                }
            }
        });

        await image.SaveAsPngAsync(outputPath, cancellationToken);
    }

    private TextLayout CreateLayout(
        FontFamily fontFamily,
        string text,
        ThumbnailCanvas canvas)
    {
        for (var fontSize = canvas.MaxFontSize;
             fontSize >= canvas.MinFontSize;
             fontSize -= 2)
        {
            var font = fontFamily.CreateFont(fontSize, FontStyle.Regular);
            var lineHeight = Measure("Ágj", font).Height * 1.03f;
            var lines = Wrap(text, font, canvas);
            var totalHeight = lines.Count * lineHeight;
            var availableHeight =
                canvas.Height - (canvas.SafeMarginVertical * 2);
            if (lines.Count <= options.MaxLines && totalHeight <= availableHeight)
            {
                return new TextLayout(
                    font,
                    lines,
                    lineHeight,
                    totalHeight,
                    (canvas.Height - totalHeight) / 2f);
            }
        }

        throw new ProviderException(
            "O título do roteiro ficou longo demais para caber na thumbnail.");
    }

    private IReadOnlyList<TextLine> Wrap(
        string text,
        Font font,
        ThumbnailCanvas canvas)
    {
        var words = text.Split(
            ' ',
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var spaceWidth = Measure(" ", font).Width;
        var maxWidth = canvas.Width - (canvas.SafeMarginHorizontal * 2);
        var lines = new List<TextLine>();
        var current = new List<TextToken>();
        var currentWidth = 0f;

        foreach (var word in words)
        {
            var wordWidth = Measure(word, font).Width;
            if (wordWidth > maxWidth)
            {
                return Enumerable
                    .Range(0, options.MaxLines + 1)
                    .Select(_ => new TextLine([], 0))
                    .ToArray();
            }

            var tokenWidth = wordWidth + (current.Count > 0 ? spaceWidth : 0);
            if (current.Count > 0 && currentWidth + tokenWidth > maxWidth)
            {
                lines.Add(new TextLine(current.ToArray(), currentWidth));
                current = [];
                currentWidth = 0;
                tokenWidth = wordWidth;
            }

            var tokenText = current.Count > 0 ? " " + word : word;
            current.Add(new TextToken(tokenText, tokenWidth));
            currentWidth += tokenWidth;
        }

        if (current.Count > 0)
        {
            lines.Add(new TextLine(current.ToArray(), currentWidth));
        }

        return lines;
    }

    private FontFamily LoadFontFamily()
    {
        var fontPath = Path.IsPathRooted(options.FontPath)
            ? Path.GetFullPath(options.FontPath)
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, options.FontPath));
        if (!File.Exists(fontPath))
        {
            throw new InvalidOperationException(
                $"A fonte configurada para thumbnails não foi encontrada: {fontPath}");
        }

        var collection = new FontCollection();
        return collection.Add(fontPath);
    }

    private static FontRectangle Measure(string text, Font font) =>
        TextMeasurer.MeasureSize(text, new TextOptions(font));

    private static HashSet<string> CreateHighlightTokens(
        IReadOnlyList<string> highlightedWords) =>
        highlightedWords
            .SelectMany(value => value.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(NormalizeToken)
            .Where(value => value.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string NormalizeQuestion(string value) =>
        string.Join(
            ' ',
            value.Split(
                [' ', '\r', '\n', '\t'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private static string NormalizeToken(string value)
    {
        var builder = new StringBuilder();
        foreach (var character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) !=
                UnicodeCategory.NonSpacingMark &&
                char.IsLetterOrDigit(character))
            {
                builder.Append(char.ToUpperInvariant(character));
            }
        }

        return builder.ToString();
    }

    private static Color ParseColor(string value, string optionName)
    {
        try
        {
            return Color.ParseHex(value);
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException)
        {
            throw new InvalidOperationException(
                $"A cor configurada em Thumbnail:{optionName} é inválida.",
                exception);
        }
    }

    private sealed record TextToken(string Text, float Width);

    private sealed record TextLine(
        IReadOnlyList<TextToken> Tokens,
        float Width);

    private sealed record TextLayout(
        Font Font,
        IReadOnlyList<TextLine> Lines,
        float LineHeight,
        float TotalHeight,
        float Top);
}

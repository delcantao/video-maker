using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ThumbnailGenerationService(
    IThumbnailBackgroundGenerationService backgroundGeneration,
    ThumbnailComposer composer,
    LocalFileStorage storage,
    IOptions<ThumbnailOptions> thumbnailOptions) : IThumbnailGenerationService
{
    private static readonly HashSet<string> HighlightStopWords =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "a",
            "ao",
            "aos",
            "as",
            "com",
            "como",
            "da",
            "das",
            "de",
            "do",
            "dos",
            "e",
            "em",
            "é",
            "na",
            "nas",
            "no",
            "nos",
            "o",
            "os",
            "para",
            "por",
            "qual",
            "quais",
            "que",
            "são",
            "se",
            "um",
            "uma"
        };
    private readonly ThumbnailOptions _options = thumbnailOptions.Value;

    public async Task<ThumbnailGenerationResult> GenerateAsync(
        ThumbnailGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var brief = BuildBrief(request);
        var isInstagram = request.Format == ThumbnailFormat.Instagram;
        var canvas = isInstagram
            ? _options.InstagramCanvas()
            : _options.YouTubeCanvas();
        var generationWidth = isInstagram
            ? _options.InstagramGenerationWidth
            : _options.Width;
        var generationHeight = isInstagram
            ? _options.InstagramGenerationHeight
            : _options.Height;
        var prompt = BuildBackgroundPrompt(brief, request.Format);
        var background = await backgroundGeneration.GenerateAsync(
            new ThumbnailBackgroundGenerationRequest
            {
                ProjectId = request.ProjectId,
                Attempt = request.Attempt,
                Prompt = prompt,
                Width = generationWidth,
                Height = generationHeight
            },
            cancellationToken);

        var backgroundPath = storage.GetProjectFile(
            request.ProjectId,
            "thumbnail",
            isInstagram ? "background-instagram.png" : "background.png");
        await File.WriteAllBytesAsync(
            storage.PrepareFile(backgroundPath),
            background.ImageBytes,
            cancellationToken);

        var thumbnailPath = storage.GetProjectFile(
            request.ProjectId,
            "thumbnail",
            isInstagram ? "thumbnail-instagram.png" : "thumbnail.png");
        await composer.ComposeAsync(
            background.ImageBytes,
            brief.Title,
            brief.HighlightedWords,
            storage.PrepareFile(thumbnailPath),
            canvas,
            cancellationToken);

        return new ThumbnailGenerationResult
        {
            ThumbnailFilePath = thumbnailPath,
            BackgroundFilePath = backgroundPath,
            Question = brief.Title,
            Provider = background.Provider,
            Model = background.Model,
            ExternalRequestId = background.ExternalRequestId
        };
    }

    private static ThumbnailBrief BuildBrief(
        ThumbnailGenerationRequest request)
    {
        var title = NormalizeTitle(
            string.IsNullOrWhiteSpace(request.VideoTitle)
                ? request.OriginalQuestion
                : request.VideoTitle);
        var theme = NormalizeTitle(
            string.IsNullOrWhiteSpace(request.OriginalQuestion)
                ? title
                : request.OriginalQuestion);
        var visualElements = request.ScenePrompts
            .Where(prompt => !string.IsNullOrWhiteSpace(prompt))
            .Select(prompt => NormalizeVisualElement(prompt))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(4)
            .ToList();
        if (visualElements.Count == 0)
        {
            visualElements.Add(theme);
        }

        var titleWords = Regex.Matches(
                title,
                @"[\p{L}\p{M}\p{N}]+")
            .Select(match => match.Value)
            .ToArray();
        var highlightedWords = titleWords
            .Where(word =>
                word.Length >= 4 &&
                !HighlightStopWords.Contains(word))
            .OrderByDescending(word => word.Length)
            .Take(3)
            .ToArray();
        if (highlightedWords.Length == 0)
        {
            highlightedWords = titleWords.Take(2).ToArray();
        }

        return new ThumbnailBrief(
            title,
            theme,
            visualElements,
            highlightedWords);
    }

    private static string NormalizeTitle(string value)
    {
        var normalized = string.Join(
            ' ',
            value.Split(
                [' ', '\r', '\n', '\t'],
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries));
        return string.IsNullOrWhiteSpace(normalized)
            ? "Entenda este assunto"
            : normalized;
    }

    private static string NormalizeVisualElement(string value)
    {
        const int maximumLength = 240;
        var normalized = NormalizeTitle(value);
        return normalized.Length <= maximumLength
            ? normalized
            : normalized[..maximumLength].TrimEnd();
    }

    private static string BuildBackgroundPrompt(
        ThumbnailBrief brief,
        ThumbnailFormat format)
    {
        var elements = brief.VisualElements.Count == 0
            ? brief.Theme
            : string.Join(", ", brief.VisualElements);
        var aspectRatio = format == ThumbnailFormat.Instagram ? "4:5" : "16:9";
        return
            $"Gere uma imagem de fundo para uma thumbnail educativa em formato {aspectRatio}.\n" +
            $"Tema: “{brief.Theme}”.\n" +
            $"Título que será exibido posteriormente: “{brief.Title}”.\n" +
            $"Elementos visuais relevantes: {elements}.\n" +
            "A imagem deve representar claramente o assunto e usar cores coerentes com ele.\n" +
            "Crie uma composição profissional, chamativa e com profundidade.\n" +
            "Preserve uma área limpa e com bom contraste no centro para aplicação posterior de texto grande.\n" +
            "Não inclua textos, letras, números, logotipos ou marcas-d’água.";
    }

    private sealed record ThumbnailBrief(
        string Title,
        string Theme,
        IReadOnlyList<string> VisualElements,
        IReadOnlyList<string> HighlightedWords);
}

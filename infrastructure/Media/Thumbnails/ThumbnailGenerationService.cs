using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ThumbnailGenerationService(
    IThumbnailBriefGenerationService briefGeneration,
    IThumbnailBackgroundGenerationService backgroundGeneration,
    ThumbnailComposer composer,
    LocalFileStorage storage,
    IOptions<ThumbnailOptions> thumbnailOptions) : IThumbnailGenerationService
{
    private readonly ThumbnailOptions _options = thumbnailOptions.Value;

    public async Task<ThumbnailGenerationResult> GenerateAsync(
        ThumbnailGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var brief = await briefGeneration.GenerateAsync(
            new ThumbnailBriefGenerationRequest
            {
                ProjectId = request.ProjectId,
                Attempt = request.Attempt,
                OriginalQuestion = request.OriginalQuestion,
                VideoTitle = request.VideoTitle,
                Script = request.Script,
                ScenePrompts = request.ScenePrompts
            },
            cancellationToken);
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
            brief.Question,
            brief.HighlightedWords,
            storage.PrepareFile(thumbnailPath),
            canvas,
            cancellationToken);

        return new ThumbnailGenerationResult
        {
            ThumbnailFilePath = thumbnailPath,
            BackgroundFilePath = backgroundPath,
            Question = brief.Question,
            Provider = background.Provider,
            Model = background.Model,
            ExternalRequestId = background.ExternalRequestId
        };
    }

    private static string BuildBackgroundPrompt(
        GeneratedThumbnailBrief brief,
        ThumbnailFormat format)
    {
        var elements = brief.VisualElements.Count == 0
            ? brief.Theme
            : string.Join(", ", brief.VisualElements);
        var aspectRatio = format == ThumbnailFormat.Instagram ? "4:5" : "16:9";
        return
            $"Gere uma imagem de fundo para uma thumbnail educativa em formato {aspectRatio}.\n" +
            $"Tema: “{brief.Theme}”.\n" +
            $"Pergunta que será exibida posteriormente: “{brief.Question}”.\n" +
            $"Elementos visuais relevantes: {elements}.\n" +
            "A imagem deve representar claramente o assunto e usar cores coerentes com ele.\n" +
            "Crie uma composição profissional, chamativa e com profundidade.\n" +
            "Preserve uma área limpa e com bom contraste no centro para aplicação posterior de texto grande.\n" +
            "Não inclua textos, letras, números, logotipos ou marcas-d’água.";
    }
}

using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class ThumbnailGenerationService(
    ITextGenerationService textGeneration,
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
        var brief = await textGeneration.GenerateThumbnailBriefAsync(
            new ThumbnailBriefGenerationRequest
            {
                OriginalQuestion = request.OriginalQuestion,
                VideoTitle = request.VideoTitle,
                Script = request.Script,
                ScenePrompts = request.ScenePrompts
            },
            cancellationToken);
        var prompt = BuildBackgroundPrompt(brief);
        var background = await backgroundGeneration.GenerateAsync(
            new ThumbnailBackgroundGenerationRequest
            {
                Prompt = prompt,
                Width = _options.Width,
                Height = _options.Height
            },
            cancellationToken);

        var backgroundPath = storage.GetProjectFile(
            request.ProjectId,
            "thumbnail",
            "background.png");
        await File.WriteAllBytesAsync(
            storage.PrepareFile(backgroundPath),
            background.ImageBytes,
            cancellationToken);

        var thumbnailPath = storage.GetProjectFile(
            request.ProjectId,
            "thumbnail",
            "thumbnail.png");
        await composer.ComposeAsync(
            background.ImageBytes,
            brief.Question,
            brief.HighlightedWords,
            storage.PrepareFile(thumbnailPath),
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

    private static string BuildBackgroundPrompt(GeneratedThumbnailBrief brief)
    {
        var elements = brief.VisualElements.Count == 0
            ? brief.Theme
            : string.Join(", ", brief.VisualElements);
        return
            "Gere uma imagem de fundo para uma thumbnail educativa em formato 16:9.\n" +
            $"Tema: “{brief.Theme}”.\n" +
            $"Pergunta que será exibida posteriormente: “{brief.Question}”.\n" +
            $"Elementos visuais relevantes: {elements}.\n" +
            "A imagem deve representar claramente o assunto e usar cores coerentes com ele.\n" +
            "Crie uma composição profissional, chamativa e com profundidade.\n" +
            "Preserve uma área limpa e com bom contraste no centro para aplicação posterior de texto grande.\n" +
            "Não inclua textos, letras, números, logotipos ou marcas-d’água.";
    }
}

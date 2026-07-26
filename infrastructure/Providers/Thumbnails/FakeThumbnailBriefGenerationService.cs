using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class FakeThumbnailBriefGenerationService(
    IOptions<AiProviderOptions> options) : IThumbnailBriefGenerationService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, options.Value.Fake.DelayMilliseconds);

    public async Task<GeneratedThumbnailBrief> GenerateAsync(
        ThumbnailBriefGenerationRequest request,
        CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }

        var topic = NormalizeTopic(request.VideoTitle, request.OriginalQuestion);
        var words = topic
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(8)
            .ToArray();
        var compactTopic = string.Join(' ', words);

        return new GeneratedThumbnailBrief
        {
            Question = $"O que realmente explica {compactTopic}?",
            Theme = topic,
            VisualElements =
            [
                topic,
                "profundidade cinematográfica",
                "elementos educativos relacionados ao assunto"
            ],
            HighlightedWords = words
                .OrderByDescending(word => word.Length)
                .Take(2)
                .ToArray()
        };
    }

    private static string NormalizeTopic(string videoTitle, string originalQuestion)
    {
        var topic = string.IsNullOrWhiteSpace(videoTitle)
            ? originalQuestion
            : videoTitle;
        topic = topic.Trim().TrimEnd('.', '?', '!');
        return string.IsNullOrWhiteSpace(topic) ? "este assunto" : topic;
    }
}

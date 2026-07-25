using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed partial class FakeTextGenerationService(IOptions<AiProviderOptions> options)
    : ITextGenerationService
{
    private readonly int _delayMilliseconds =
        Math.Max(0, options.Value.Fake.DelayMilliseconds);

    public async Task<GeneratedScript> GenerateScriptAsync(
        ScriptGenerationRequest request,
        CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken);
        var topic = NormalizeQuestion(request.OriginalQuestion);
        var hook = $"A resposta para “{topic}” começa por um mecanismo simples.";
        var conclusion =
            $"Quando conectamos causas, etapas e efeitos, fica mais fácil compreender {topic.ToLowerInvariant()}.";
        var narration = new StringBuilder()
            .Append($"{hook} ")
            .Append($"O ponto central é identificar quais fenômenos estão por trás de {topic.ToLowerInvariant()}. ")
            .Append("Primeiro, observamos as partes envolvidas e como elas se relacionam. ")
            .Append("Depois, acompanhamos o que muda ao longo do processo e quais efeitos aparecem no mundo real. ")
            .Append("Um exemplo concreto ajuda a ligar a explicação abstrata a algo familiar do cotidiano. ")
            .Append("Com essas peças reunidas, a resposta passa a seguir uma sequência lógica. ")
            .Append(conclusion)
            .ToString();

        return new GeneratedScript
        {
            Title = topic,
            Hook = hook,
            FullNarration = narration,
            Conclusion = conclusion,
            Provider = "Fake",
            Model = "fake-text"
        };
    }

    public async Task<IReadOnlyList<GeneratedScene>> GenerateScenesAsync(
        SceneGenerationRequest request,
        CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken);
        var sentences = SentenceSeparator()
            .Split(request.Script)
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToArray();
        var visualTypes = new[]
        {
            "title",
            "diagram",
            "ai_image",
            "diagram",
            "ai_video",
            "ai_image",
            "title"
        };

        return sentences.Select((narration, index) =>
        {
            var words = WordSeparator().Split(narration).Count(x => x.Length > 0);
            var duration = NormalizeSceneDuration(words / 2.4);
            return new GeneratedScene
            {
                Order = index + 1,
                Narration = narration,
                VisualType = visualTypes[index % visualTypes.Length],
                VisualPrompt =
                    $"Educational visual about {NormalizeQuestion(request.OriginalQuestion)}, " +
                    $"scene {index + 1}, clear subject, simple environment, natural motion, " +
                    "stable camera, soft studio lighting, clean editorial style, no text, no logos.",
                Caption = CreateCaption(narration),
                SuggestedVideoDurationSeconds = duration
            };
        }).ToArray();
    }

    private async Task DelayAsync(CancellationToken cancellationToken)
    {
        if (_delayMilliseconds > 0)
        {
            await Task.Delay(_delayMilliseconds, cancellationToken);
        }
    }

    private static int NormalizeSceneDuration(double seconds) =>
        seconds <= 5 ? 4 : seconds <= 7 ? 6 : 8;

    private static string CreateCaption(string narration)
    {
        var words = WordSeparator().Split(narration).Where(x => x.Length > 0).Take(8);
        return string.Join(' ', words);
    }

    private static string NormalizeQuestion(string question)
    {
        var normalized = LineBreaks().Replace(question.Trim(), " / ");
        normalized = normalized.TrimEnd('?', '.', ' ');
        return normalized.Length <= 180 ? normalized : normalized[..180].TrimEnd() + "…";
    }

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceSeparator();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WordSeparator();

    [GeneratedRegex(@"\r?\n+")]
    private static partial Regex LineBreaks();
}

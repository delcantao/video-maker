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
            .Append(conclusion);
        if (request.UseNaturalLength)
        {
            narration
                .Append(" Em uma explicação aprofundada, também é importante separar o que inicia o fenômeno do que apenas acontece como consequência. ")
                .Append("Essa distinção evita conclusões rápidas e permite acompanhar cada etapa sem perder a relação com a pergunta original. ")
                .Append("Ao comparar situações diferentes, conseguimos perceber quais condições realmente mudam o resultado e quais permanecem constantes. ")
                .Append("Os detalhes ganham sentido quando são organizados nessa ordem, porque deixam de parecer fatos isolados e passam a formar um mecanismo completo. ")
                .Append("Por fim, voltamos ao problema inicial com elementos suficientes para compreender não apenas o que acontece, mas também por que acontece.");
        }

        return new GeneratedScript
        {
            Title = topic,
            Hook = hook,
            FullNarration = narration.ToString(),
            Conclusion = conclusion,
            YouTubeDescription =
                $"Entenda de forma direta os mecanismos por trás de {topic.ToLowerInvariant()}.",
            YouTubeHashtags =
            [
                "#InaêResponde",
                "#Educação",
                "#Curiosidades"
            ],
            Provider = "Fake",
            Model = "fake-text"
        };
    }

    public async Task<IReadOnlyList<GeneratedScene>> GenerateScenesAsync(
        SceneGenerationRequest request,
        CancellationToken cancellationToken)
    {
        await DelayAsync(cancellationToken);
        var durations = SceneDurationPlanner.Create(request);
        var narrations = SplitNarration(request.Script, request.TargetSceneCount);
        var aiVideoEnabled =
            request.ReplaceStaticImagesWithAiVideo &&
            request.MaxAiVideoScenes > 0;
        var generatedImageType = aiVideoEnabled
            ? "ai_video"
            : "stock_video";
        var visualTypes = new[]
        {
            "title",
            "diagram",
            generatedImageType,
            "diagram",
            generatedImageType,
            generatedImageType,
            "title"
        };

        var aiVideoCount = 0;
        return narrations.Select((narration, index) =>
        {
            var visualType = request.PreferStockMedia
                ? index % 4 == 3
                    ? generatedImageType
                    : "stock_video"
                : visualTypes[index % visualTypes.Length];
            if (visualType == "ai_video")
            {
                if (aiVideoCount >= request.MaxAiVideoScenes)
                {
                    visualType = "stock_video";
                }
                else
                {
                    aiVideoCount++;
                }
            }

            return new GeneratedScene
            {
                Order = index + 1,
                Narration = narration,
                VisualType = visualType,
                VisualPrompt =
                    $"Educational visual about {NormalizeQuestion(request.OriginalQuestion)}, " +
                    $"scene {index + 1}, clear subject, simple environment, natural motion, " +
                    "stable camera, soft studio lighting, clean editorial style, no text, no logos.",
                Caption = CreateCaption(narration),
                SuggestedVideoDurationSeconds = durations[index]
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

    private static IReadOnlyList<string> SplitNarration(string script, int sceneCount)
    {
        if (sceneCount <= 0)
        {
            throw new ProviderException("A quantidade de cenas deve ser maior que zero.");
        }

        var words = WordSeparator()
            .Split(script.Trim())
            .Where(word => word.Length > 0)
            .ToArray();
        if (words.Length < sceneCount)
        {
            throw new ProviderException(
                $"O roteiro precisa ter ao menos {sceneCount} palavras para gerar " +
                $"{sceneCount} cenas.");
        }

        var scenes = new string[sceneCount];
        for (var index = 0; index < sceneCount; index++)
        {
            var start = index * words.Length / sceneCount;
            var end = (index + 1) * words.Length / sceneCount;
            scenes[index] = string.Join(' ', words[start..end]);
        }

        return scenes;
    }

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

    [GeneratedRegex(@"\s+")]
    private static partial Regex WordSeparator();

    [GeneratedRegex(@"\r?\n+")]
    private static partial Regex LineBreaks();
}

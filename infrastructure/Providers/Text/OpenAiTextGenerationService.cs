using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiTextGenerationService(
    HttpClient httpClient,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions,
    IVideoApiUsageTracker? usageTracker = null) : ITextGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TextProviderOptions _options = aiOptions.Value.Text;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    private readonly string[] _generalScriptRules =
    [
        "- Responda diretamente à pergunta original e mantenha o roteiro focado nela.",
        "- Explique assuntos complexos de forma clara, mas sem infantilizar.",
        "- Produza texto natural para narração, não texto com aparência de artigo.",
        "- Escreva frases confortáveis de pronunciar em voz alta.",
        "- Evite frases excessivamente longas, listas extensas e excesso de orações subordinadas.",
        "- Varie o tamanho das frases para manter um ritmo natural.",
        "- Use transições naturais entre as partes do raciocínio.",
        "- Adapte profundidade, vocabulário e ritmo ao público-alvo informado.",
        "- Respeite aproximadamente a duração e a quantidade de palavras solicitadas."
    ];

    private readonly string[] _narrativeStructureRules =
    [
        "- Estruture o roteiro com começo, meio e fim claramente perceptíveis, mas sem escrever títulos como introdução, desenvolvimento ou conclusão.",
        "- Na introdução, apresente a ideia central, uma pergunta provocativa, um conflito ou um fato relevante que desperte curiosidade.",
        "- A introdução deve contextualizar rapidamente o assunto e deixar claro o que será explicado.",
        "- Evite introduções genéricas como “No vídeo de hoje”, “Você já parou para pensar” ou “Neste conteúdo vamos explorar”.",
        "- No desenvolvimento, construa a explicação em uma sequência lógica.",
        "- Apresente primeiro os conceitos fundamentais e depois avance para detalhes, causas, consequências, exemplos ou comparações.",
        "- Cada novo parágrafo deve desenvolver naturalmente a ideia anterior.",
        "- Explique termos técnicos no momento em que aparecem, sem transformar o roteiro em um glossário.",
        "- Use exemplos concretos quando eles ajudarem a compreender o assunto.",
        "- Não repita a mesma informação apenas para aumentar o tamanho do roteiro.",
        "- Na conclusão, responda novamente à pergunta original de forma direta e sintetize os pontos essenciais.",
        "- A conclusão deve transmitir uma sensação real de encerramento.",
        "- Não introduza informações importantes ou novos argumentos na conclusão.",
        "- Evite conclusões genéricas como “E aí, gostou?”, “Agora você já sabe” ou pedidos de curtida e inscrição."
    ];

    private readonly string[] _factualityAndOutputRules =
    [
        "- Não invente fatos, números, exemplos, citações ou explicações para tornar o roteiro mais interessante.",
        "- Quando não houver informação suficiente para afirmar algo, deixe a limitação clara.",
        "- Não use Markdown, títulos, tópicos, instruções visuais ou marcações de cena.",
        "- Retorne somente o conteúdo solicitado, seguindo exatamente o formato JSON definido pela aplicação."
    ];

    public async Task<GeneratedScript> GenerateScriptAsync(
        ScriptGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var desiredWords = Math.Clamp(
            (int)Math.Round(request.DesiredDurationSeconds / 60d * 145),
            80,
            1_200);

        var userPrompt =
            $"""
            [DADOS DA SOLICITAÇÃO DO USUÁRIO]

            Pergunta original: {request.OriginalQuestion}
            Idioma do roteiro: {request.Language}
            Duração desejada: {request.DesiredDurationSeconds} segundos
            Quantidade aproximada: {desiredWords} palavras
            Público-alvo: {request.TargetAudience}
            Estilo de comunicação: {request.Style}
            Observações adicionais: {request.Notes ?? "nenhuma"}

            Produza um roteiro completo que responda à pergunta original.

            Distribuição narrativa aproximada:
            - Introdução: 10% a 15% do roteiro.
            - Desenvolvimento: 70% a 80% do roteiro.
            - Conclusão: 10% a 15% do roteiro.

            A estrutura deve ser perceptível pela progressão da narrativa, sem adicionar
            títulos ou rótulos como “Introdução”, “Desenvolvimento” e “Conclusão”.
            """;

        var characterPrompt = string.IsNullOrWhiteSpace(
            request.CharacterSystemPrompt)
            ? "Narre de forma educativa, clara, humana e consistente."
            : request.CharacterSystemPrompt.Trim();
        var systemPrompt =
            $"""
            Você é um roteirista especializado em vídeos educativos narrados.

            [REGRAS GERAIS DE QUALIDADE]

            Crie um roteiro no idioma solicitado pelo usuário. O roteiro deve responder
            diretamente à pergunta original e funcionar naturalmente quando falado em voz alta.

            {string.Join('\n', _generalScriptRules)}

            [ESTRUTURA NARRATIVA]

            {string.Join('\n', _narrativeStructureRules)}

            [IDENTIDADE E COMPORTAMENTO DO PERSONAGEM]

            {characterPrompt}

            [RESTRIÇÕES DE FACTUALIDADE, LINGUAGEM E FORMATO]

            {string.Join('\n', _factualityAndOutputRules)}
            """;

        var output = await SendStructuredAsync<ScriptOutput>(
            "generated_script",
            CreateScriptSchema(),
            systemPrompt,
            userPrompt,
            request.ProjectId,
            request.Attempt,
            ApiOperations.GenerateScript,
            request.Model,
            cancellationToken);

        return new GeneratedScript
        {
            Title = output.Title.Trim(),
            Hook = output.Hook.Trim(),
            FullNarration = output.FullNarration.Trim(),
            Conclusion = output.Conclusion.Trim(),
            Provider = "OpenAI",
            Model = ResolveModel(request.Model)
        };
    }

    public async Task<IReadOnlyList<GeneratedScene>> GenerateScenesAsync(
        SceneGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var plannedDurations = SceneDurationPlanner.Create(request);
        var systemPrompt =
            $"Divida o roteiro em exatamente {request.TargetSceneCount} cenas educativas coerentes. " +
            $"Cada cena deve durar entre {request.MinSceneDurationSeconds} e " +
            $"{request.MaxSceneDurationSeconds} segundos. " +
            "Não crie uma cena para cada frase curta e não misture conceitos diferentes. " +
            "Narration e caption devem estar em português do Brasil. " +
            "VisualPrompt deve estar obrigatoriamente em inglês e descrever sujeito, ambiente, movimento, " +
            "câmera, iluminação e estilo. Nunca peça texto, letras, legendas, logos ou marcas na imagem. " +
            "Use somente estes visual_type: ai_video, ai_image, diagram, title, stock_video.";
        var userPrompt =
            $"Pergunta: {request.OriginalQuestion}\n" +
            $"Formato: {request.VideoFormat}\n" +
            $"Duração desejada: {request.DesiredDurationSeconds} segundos\n" +
            $"Quantidade obrigatória: exatamente {request.TargetSceneCount} cenas\n" +
            $"Duração por cena: de {request.MinSceneDurationSeconds} a " +
            $"{request.MaxSceneDurationSeconds} segundos\n" +
            $"Roteiro completo:\n{request.Script}";
        var output = await SendStructuredAsync<ScenesOutput>(
            "generated_scenes",
            CreateScenesSchema(request),
            systemPrompt,
            userPrompt,
            request.ProjectId,
            request.Attempt,
            ApiOperations.GenerateScenes,
            request.Model,
            cancellationToken);

        if (output.Scenes.Count != request.TargetSceneCount)
        {
            throw new ProviderException(
                $"A OpenAI retornou {output.Scenes.Count} cenas; eram esperadas " +
                $"{request.TargetSceneCount}.");
        }

        var allowedTypes = new HashSet<string>(
            ["ai_video", "ai_image", "diagram", "title", "stock_video"],
            StringComparer.OrdinalIgnoreCase);
        return output.Scenes
            .OrderBy(x => x.Order)
            .Select((scene, index) =>
            {
                var visualType = allowedTypes.Contains(scene.VisualType)
                    ? scene.VisualType.ToLowerInvariant()
                    : "ai_image";
                return new GeneratedScene
                {
                    Order = index + 1,
                    Narration = scene.Narration.Trim(),
                    VisualType = visualType,
                    VisualPrompt = scene.VisualPrompt.Trim(),
                    Caption = scene.Caption.Trim(),
                    SuggestedVideoDurationSeconds = plannedDurations[index]
                };
            })
            .ToArray();
    }

    private async Task<T> SendStructuredAsync<T>(
        string schemaName,
        object schema,
        string systemPrompt,
        string userPrompt,
        Guid projectId,
        int attempt,
        string operation,
        string? modelOverride,
        CancellationToken cancellationToken)
    {
        var model = ResolveModel(modelOverride);
        var body = new
        {
            model,
            input = new object[]
            {
                new { role = "system", content = systemPrompt },
                new { role = "user", content = userPrompt }
            },
            reasoning = new { effort = "low" },
            text = new
            {
                format = new
                {
                    type = "json_schema",
                    name = schemaName,
                    strict = true,
                    schema
                }
            }
        };

        var usageId = await StartUsageAsync(
            projectId,
            operation,
            attempt,
            model,
            cancellationToken);
        using var response = await SendResponseAsync(
            body,
            usageId,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var exception = CreateError(response.StatusCode);
            await FailUsageAsync(
                usageId,
                exception,
                ProviderUsageCapture.RequestOnly(response));
            throw exception;
        }

        ApiUsageCompletion? capturedUsage = null;
        try
        {
            await using var responseStream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                responseStream,
                cancellationToken: cancellationToken);
            capturedUsage = ProviderUsageCapture.OpenAi(
                document.RootElement,
                response);
            var outputText = ExtractOutputText(document.RootElement);
            var result = JsonSerializer.Deserialize<T>(outputText, JsonOptions)
                ?? throw new JsonException("Resposta estruturada vazia.");
            await CompleteUsageAsync(
                usageId,
                capturedUsage,
                cancellationToken);
            return result;
        }
        catch (JsonException exception)
        {
            var providerException = new ProviderException(
                "A OpenAI retornou uma resposta estruturada inválida.",
                innerException: exception);
            await FailUsageAsync(
                usageId,
                providerException,
                capturedUsage);
            throw providerException;
        }
        catch (ProviderException exception)
        {
            await FailUsageAsync(usageId, exception, capturedUsage);
            throw;
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            await CancelUsageAsync(usageId);
            throw;
        }
        catch (Exception exception)
        {
            await FailUsageAsync(usageId, exception, capturedUsage);
            throw;
        }
    }

    private async Task<HttpResponseMessage> SendResponseAsync(
        object body,
        Guid usageId,
        CancellationToken cancellationToken)
    {
        try
        {
            return await HttpRetry.SendAsync(
                httpClient,
                () =>
                {
                    var message = new HttpRequestMessage(
                        HttpMethod.Post,
                        "responses");
                    message.Headers.Authorization =
                        new AuthenticationHeaderValue("Bearer", _options.ApiKey);
                    message.Content = JsonContent.Create(
                        body,
                        options: JsonOptions);
                    return message;
                },
                _maxAttempts,
                cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            await CancelUsageAsync(usageId);
            throw;
        }
        catch (Exception exception)
        {
            await FailUsageAsync(usageId, exception, null);
            throw;
        }
    }

    private async Task<Guid> StartUsageAsync(
        Guid projectId,
        string operation,
        int attempt,
        string model,
        CancellationToken cancellationToken)
    {
        if (usageTracker is null || projectId == Guid.Empty)
        {
            return Guid.Empty;
        }

        return await usageTracker.StartAsync(
            new ApiUsageStart(
                projectId,
                null,
                ApiProviders.OpenAi,
                operation,
                model,
                attempt),
            cancellationToken);
    }

    private string ResolveModel(string? model) =>
        string.IsNullOrWhiteSpace(model) ? _options.Model : model.Trim();

    private Task CompleteUsageAsync(
        Guid usageId,
        ApiUsageCompletion completion,
        CancellationToken cancellationToken) =>
        usageTracker is null || usageId == Guid.Empty
            ? Task.CompletedTask
            : usageTracker.CompleteAsync(
                usageId,
                completion,
                cancellationToken);

    private Task FailUsageAsync(
        Guid usageId,
        Exception exception,
        ApiUsageCompletion? completion) =>
        usageTracker is null || usageId == Guid.Empty
            ? Task.CompletedTask
            : usageTracker.FailAsync(
                usageId,
                exception.GetType().Name,
                exception is ProviderException providerException
                    ? providerException.UserMessage
                    : "Falha ao processar a resposta da OpenAI.",
                completion,
                CancellationToken.None);

    private Task CancelUsageAsync(Guid usageId) =>
        usageTracker is null || usageId == Guid.Empty
            ? Task.CompletedTask
            : usageTracker.CancelAsync(usageId, CancellationToken.None);

    private static string ExtractOutputText(JsonElement root)
    {
        if (!root.TryGetProperty("output", out var output))
        {
            throw new ProviderException("A OpenAI não retornou conteúdo.");
        }

        foreach (var item in output.EnumerateArray())
        {
            if (!item.TryGetProperty("type", out var itemType) ||
                itemType.GetString() != "message" ||
                !item.TryGetProperty("content", out var content))
            {
                continue;
            }

            foreach (var contentItem in content.EnumerateArray())
            {
                var type = contentItem.GetProperty("type").GetString();
                if (type == "refusal")
                {
                    throw new ProviderException("A OpenAI recusou a geração deste conteúdo.");
                }

                if (type == "output_text" &&
                    contentItem.TryGetProperty("text", out var text))
                {
                    return text.GetString()
                        ?? throw new ProviderException("A OpenAI retornou conteúdo vazio.");
                }
            }
        }

        throw new ProviderException("A OpenAI não retornou o texto esperado.");
    }

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException("Não foi possível autenticar na OpenAI."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "A OpenAI limitou temporariamente as solicitações.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "A OpenAI está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException("A OpenAI rejeitou a solicitação de geração.")
        };

    private static object CreateScriptSchema() => new
    {
        type = "object",
        properties = new
        {
            title = new { type = "string" },
            hook = new { type = "string" },
            full_narration = new { type = "string" },
            conclusion = new { type = "string" }
        },
        required = new[] { "title", "hook", "full_narration", "conclusion" },
        additionalProperties = false
    };

    private static object CreateScenesSchema(SceneGenerationRequest request) => new
    {
        type = "object",
        properties = new
        {
            scenes = new
            {
                type = "array",
                minItems = request.TargetSceneCount,
                maxItems = request.TargetSceneCount,
                items = new
                {
                    type = "object",
                    properties = new
                    {
                        order = new { type = "integer" },
                        narration = new { type = "string" },
                        visual_type = new
                        {
                            type = "string",
                            @enum = new[] { "ai_video", "ai_image", "diagram", "title", "stock_video" }
                        },
                        visual_prompt = new { type = "string" },
                        caption = new { type = "string" },
                        suggested_video_duration_seconds = new
                        {
                            type = "integer",
                            minimum = request.MinSceneDurationSeconds,
                            maximum = request.MaxSceneDurationSeconds
                        }
                    },
                    required = new[]
                    {
                        "order",
                        "narration",
                        "visual_type",
                        "visual_prompt",
                        "caption",
                        "suggested_video_duration_seconds"
                    },
                    additionalProperties = false
                }
            }
        },
        required = new[] { "scenes" },
        additionalProperties = false
    };

    private sealed class ScriptOutput
    {
        public string Title { get; set; } = "";
        public string Hook { get; set; } = "";

        [JsonPropertyName("full_narration")]
        public string FullNarration { get; set; } = "";

        public string Conclusion { get; set; } = "";
    }

    private sealed class ScenesOutput
    {
        public List<SceneOutput> Scenes { get; set; } = [];
    }

    private sealed class SceneOutput
    {
        public int Order { get; set; }
        public string Narration { get; set; } = "";

        [JsonPropertyName("visual_type")]
        public string VisualType { get; set; } = "";

        [JsonPropertyName("visual_prompt")]
        public string VisualPrompt { get; set; } = "";

        public string Caption { get; set; } = "";

        [JsonPropertyName("suggested_video_duration_seconds")]
        public int SuggestedVideoDurationSeconds { get; set; }
    }
}

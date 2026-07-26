using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiTextGenerationService(
    HttpClient httpClient,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions) : ITextGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TextProviderOptions _options = aiOptions.Value.Text;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    private readonly string[] _scriptPrompt =
    [
        "- Explique assuntos complexos de forma clara, mas sem infantilizar.",
        "- Produza texto natural para narração, não texto com aparência de artigo.",
        "- Evite introduções genéricas como “No vídeo de hoje”.",
        "- Comece com uma pergunta, fato surpreendente ou conflito relevante.",
        "- Cada frase deve ser confortável de falar em voz alta.",
        "- Não use frases excessivamente longas.",
        "- Divida o conteúdo em cenas visualmente representáveis.",
        "- Não invente fatos para deixar o roteiro mais interessante.",
        "- Adapte profundidade, vocabulário e ritmo ao público informado.",
        "- Retorne estrutura consistente em JSON quando solicitado.",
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
            $"Pergunta original: {request.OriginalQuestion}\n" +
            $"Idioma: {request.Language}\n" +
            $"Duração desejada: {request.DesiredDurationSeconds} segundos, aproximadamente {desiredWords} palavras\n" +
            $"Público-alvo: {request.TargetAudience}\n" +
            $"Estilo: {request.Style}\n" +
            $"Observações: {request.Notes ?? "nenhuma"}";
        var systemPrompt =
            "Crie um roteiro educativo em português do Brasil que responda diretamente à pergunta. " +
            "Evite introduções genéricas e fatos não sustentados. Explique termos técnicos de forma natural. " +
            "O texto deve funcionar como narração, sem Markdown, sem instruções visuais e sem marcações de cena. " +
            string.Join('\n', _scriptPrompt) +
            "O hook deve começar pela resposta ou pela ideia central. A conclusão deve sintetizar a explicação.";

        var output = await SendStructuredAsync<ScriptOutput>(
            "generated_script",
            CreateScriptSchema(),
            systemPrompt,
            userPrompt,
            cancellationToken);

        return new GeneratedScript
        {
            Title = output.Title.Trim(),
            Hook = output.Hook.Trim(),
            FullNarration = output.FullNarration.Trim(),
            Conclusion = output.Conclusion.Trim(),
            Provider = "OpenAI",
            Model = _options.Model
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

    public async Task<GeneratedThumbnailBrief> GenerateThumbnailBriefAsync(
        ThumbnailBriefGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var systemPrompt =
            "Você é um editor de thumbnails educativas. Crie uma pergunta curta, " +
            "curiosa e fiel ao conteúdo, capaz de despertar vontade de clicar sem fazer " +
            "promessas enganosas. Não copie literalmente a pergunta original. " +
            "Use português do Brasil, preserve acentos e pontuação e limite a pergunta " +
            "a no máximo 12 palavras. Identifique também o tema visual, de 3 a 6 elementos " +
            "concretos para o fundo e de 1 a 3 palavras da própria pergunta que merecem destaque. " +
            "Cada item de highlighted_words deve aparecer exatamente na pergunta.";
        var scenePrompts = request.ScenePrompts.Count == 0
            ? "nenhum"
            : string.Join("\n- ", request.ScenePrompts.Take(10));
        var userPrompt =
            $"Pergunta original: {request.OriginalQuestion}\n" +
            $"Título do vídeo: {request.VideoTitle}\n" +
            $"Roteiro completo:\n{request.Script}\n" +
            $"Prompts visuais das cenas:\n- {scenePrompts}";

        var output = await SendStructuredAsync<ThumbnailBriefOutput>(
            "thumbnail_brief",
            CreateThumbnailBriefSchema(),
            systemPrompt,
            userPrompt,
            cancellationToken);
        var question = output.Question.Trim();
        if (string.IsNullOrWhiteSpace(question) || question.Length > 120)
        {
            throw new ProviderException(
                "A OpenAI não retornou uma pergunta curta válida para a thumbnail.");
        }

        var highlightedWords = output.HighlightedWords
            .Select(word => word.Trim())
            .Where(word =>
                word.Length > 0 &&
                question.Contains(word, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToArray();

        return new GeneratedThumbnailBrief
        {
            Question = question,
            Theme = output.Theme.Trim(),
            VisualElements = output.VisualElements
                .Select(element => element.Trim())
                .Where(element => element.Length > 0)
                .Take(6)
                .ToArray(),
            HighlightedWords = highlightedWords
        };
    }

    private async Task<T> SendStructuredAsync<T>(
        string schemaName,
        object schema,
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            model = _options.Model,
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

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, "responses");
                message.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", _options.ApiKey);
                message.Content = JsonContent.Create(body, options: JsonOptions);
                return message;
            },
            _maxAttempts,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw CreateError(response.StatusCode);
        }

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        var outputText = ExtractOutputText(document.RootElement);
        try
        {
            return JsonSerializer.Deserialize<T>(outputText, JsonOptions)
                ?? throw new JsonException("Resposta estruturada vazia.");
        }
        catch (JsonException exception)
        {
            throw new ProviderException(
                "A OpenAI retornou uma resposta estruturada inválida.",
                innerException: exception);
        }
    }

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

    private static object CreateThumbnailBriefSchema() => new
    {
        type = "object",
        properties = new
        {
            question = new { type = "string" },
            theme = new { type = "string" },
            visual_elements = new
            {
                type = "array",
                minItems = 3,
                maxItems = 6,
                items = new { type = "string" }
            },
            highlighted_words = new
            {
                type = "array",
                minItems = 1,
                maxItems = 3,
                items = new { type = "string" }
            }
        },
        required = new[]
        {
            "question",
            "theme",
            "visual_elements",
            "highlighted_words"
        },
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

    private sealed class ThumbnailBriefOutput
    {
        public string Question { get; set; } = "";
        public string Theme { get; set; } = "";

        [JsonPropertyName("visual_elements")]
        public List<string> VisualElements { get; set; } = [];

        [JsonPropertyName("highlighted_words")]
        public List<string> HighlightedWords { get; set; } = [];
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

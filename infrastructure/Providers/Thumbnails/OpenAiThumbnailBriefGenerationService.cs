using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiThumbnailBriefGenerationService(
    HttpClient httpClient,
    IOptions<ThumbnailOptions> thumbnailOptions,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions,
    IVideoApiUsageTracker? usageTracker = null) : IThumbnailBriefGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly ThumbnailTextOptions _options = thumbnailOptions.Value.Text;
    private readonly string _apiKey =
        string.IsNullOrWhiteSpace(thumbnailOptions.Value.Text.ApiKey)
            ? aiOptions.Value.Text.ApiKey
            : thumbnailOptions.Value.Text.ApiKey;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<GeneratedThumbnailBrief> GenerateAsync(
        ThumbnailBriefGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var usage = await ApiUsageSession.StartAsync(
            usageTracker,
            new ApiUsageStart(
                request.ProjectId,
                null,
                ApiProviders.OpenAi,
                ApiOperations.GenerateThumbnailTitle,
                _options.Model,
                request.Attempt),
            cancellationToken);
        try
        {
            return await GenerateCoreAsync(request, usage, cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            await usage.CancelAsync();
            throw;
        }
        catch (Exception exception)
        {
            await usage.FailAsync(exception);
            throw;
        }
    }

    private async Task<GeneratedThumbnailBrief> GenerateCoreAsync(
        ThumbnailBriefGenerationRequest request,
        ApiUsageSession usage,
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
                    name = "thumbnail_brief",
                    strict = true,
                    schema = CreateSchema()
                }
            }
        };

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, "responses");
                message.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", _apiKey);
                message.Content = JsonContent.Create(body, options: JsonOptions);
                return message;
            },
            _maxAttempts,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var exception = CreateError(response.StatusCode);
            await usage.FailAsync(
                exception,
                ProviderUsageCapture.RequestOnly(response));
            throw exception;
        }

        await using var responseStream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        var capturedUsage = ProviderUsageCapture.OpenAi(
            document.RootElement,
            response);
        usage.Capture(capturedUsage);
        ThumbnailBriefOutput output;
        try
        {
            output = JsonSerializer.Deserialize<ThumbnailBriefOutput>(
                    ExtractOutputText(document.RootElement),
                    JsonOptions)
                ?? throw new JsonException("Resposta estruturada vazia.");
        }
        catch (JsonException exception)
        {
            throw new ProviderException(
                "A OpenAI retornou um texto de thumbnail inválido.",
                innerException: exception);
        }

        var question = output.Question.Trim();
        if (string.IsNullOrWhiteSpace(question) || question.Length > 120)
        {
            throw new ProviderException(
                "A OpenAI não retornou uma pergunta curta válida para a thumbnail.");
        }

        var result = new GeneratedThumbnailBrief
        {
            Question = question,
            Theme = output.Theme.Trim(),
            VisualElements = output.VisualElements
                .Select(element => element.Trim())
                .Where(element => element.Length > 0)
                .Take(6)
                .ToArray(),
            HighlightedWords = output.HighlightedWords
                .Select(word => word.Trim())
                .Where(word =>
                    word.Length > 0 &&
                    question.Contains(word, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(3)
                .ToArray()
        };
        await usage.CompleteAsync(capturedUsage, cancellationToken);
        return result;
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
                    throw new ProviderException(
                        "A OpenAI recusou a geração do texto da thumbnail.");
                }

                if (type == "output_text" &&
                    contentItem.TryGetProperty("text", out var text))
                {
                    return text.GetString()
                        ?? throw new ProviderException(
                            "A OpenAI retornou conteúdo vazio.");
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
            _ => new ProviderException(
                "A OpenAI rejeitou a geração do texto da thumbnail.")
        };

    private static object CreateSchema() => new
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

    private sealed class ThumbnailBriefOutput
    {
        public string Question { get; set; } = "";
        public string Theme { get; set; } = "";

        [JsonPropertyName("visual_elements")]
        public List<string> VisualElements { get; set; } = [];

        [JsonPropertyName("highlighted_words")]
        public List<string> HighlightedWords { get; set; } = [];
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiContentIdeaNormalizationProvider(
    HttpClient httpClient,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<ManualContentIdeasOptions> manualOptions,
    IOptions<ShortsOptions> shortsOptions)
    : IContentIdeaNormalizationProvider
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly TextProviderOptions _textOptions = aiOptions.Value.Text;
    private readonly ManualContentIdeasOptions _manualOptions =
        manualOptions.Value;
    private readonly ShortsOptions _shortsOptions = shortsOptions.Value;

    public async Task<ContentIdeaNormalizationResult> NormalizeAsync(
        ContentIdeaNormalizationRequest request,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_textOptions.ApiKey))
        {
            throw new ProviderException(
                "Configure AiProviders:Text:ApiKey para analisar ideias manuais.");
        }

        var durationRange = SceneDurationPlanner.GetTotalDurationRange(
            _shortsOptions.TargetSceneCount,
            _shortsOptions.MinSceneDurationSeconds,
            _shortsOptions.MaxSceneDurationSeconds);
        var alternativeInstruction = request.GenerateAlternativeApproach
            ? $"""
               Já existe conteúdo semelhante.
               Pergunta existente: {request.ExistingQuestion}
               Abordagem existente: {request.ExistingApproach ?? "não informada"}

               Crie uma abordagem claramente diferente, sem repetir a explicação,
               a analogia ou o gancho do conteúdo existente.
               """
            : "";
        var body = new
        {
            model = _manualOptions.Model,
            input = new object[]
            {
                new
                {
                    role = "system",
                    content =
                        """
                        Você transforma ideias curtas de um administrador em briefings
                        estruturados para vídeos educativos verticais e curtos.
                        A entrada pode ser pergunta, assunto, frase incompleta ou ideia vaga.
                        Escolha uma pergunta principal clara, interessante e factual.
                        O título pode despertar curiosidade, sem prometer algo falso.
                        Não invente dados. Retorne somente o JSON exigido.
                        """
                },
                new
                {
                    role = "user",
                    content =
                        $"""
                        Ideia original: {request.RawInput.Trim()}

                        {alternativeInstruction}

                        Gere pergunta principal, título provisório, assunto, categoria,
                        resumo da abordagem, gancho inicial, pontos essenciais, palavras-chave,
                        duração sugerida entre {durationRange.Minimum} e
                        {durationRange.Maximum} segundos, nível de complexidade
                        e possíveis termos de pesquisa.
                        """
                }
            },
            reasoning = new { effort = "low" },
            text = new
            {
                format = new
                {
                    type = "json_schema",
                    name = "manual_content_idea",
                    strict = true,
                    schema = CreateSchema(
                        durationRange.Minimum,
                        durationRange.Maximum)
                }
            }
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, "responses");
        message.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", _textOptions.ApiKey);
        message.Content = JsonContent.Create(body, options: JsonOptions);
        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ProviderException(
                response.StatusCode is System.Net.HttpStatusCode.Unauthorized
                    or System.Net.HttpStatusCode.Forbidden
                    ? "A OpenAI recusou a chave usada para analisar a ideia."
                    : "Não foi possível analisar a ideia com a OpenAI.");
        }

        try
        {
            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            var root = document.RootElement;
            var json = ExtractOutputText(root);
            var brief = JsonSerializer.Deserialize<ManualContentIdeaBrief>(
                json,
                JsonOptions)
                ?? throw new JsonException("Briefing vazio.");
            Validate(
                brief,
                durationRange.Minimum,
                durationRange.Maximum);
            var (inputTokens, outputTokens) = ReadUsage(root);
            return new ContentIdeaNormalizationResult(
                brief,
                ApiProviders.OpenAi,
                _manualOptions.Model,
                inputTokens,
                outputTokens,
                root.TryGetProperty("usage", out var usage)
                    ? usage.GetRawText()
                    : null);
        }
        catch (JsonException exception)
        {
            throw new ProviderException(
                "A IA retornou um briefing inválido para a ideia.",
                innerException: exception);
        }
    }

    private static object CreateSchema(
        int minimumDurationSeconds,
        int maximumDurationSeconds) => new
    {
        type = "object",
        additionalProperties = false,
        required = new[]
        {
            "normalizedQuestion",
            "provisionalTitle",
            "subject",
            "category",
            "approach",
            "hook",
            "mainPoints",
            "keywords",
            "suggestedDurationSeconds",
            "complexity",
            "searchTerms"
        },
        properties = new
        {
            normalizedQuestion = new { type = "string" },
            provisionalTitle = new { type = "string" },
            subject = new { type = "string" },
            category = new { type = "string" },
            approach = new { type = "string" },
            hook = new { type = "string" },
            mainPoints = new
            {
                type = "array",
                minItems = 2,
                maxItems = 8,
                items = new { type = "string" }
            },
            keywords = new
            {
                type = "array",
                minItems = 1,
                maxItems = 10,
                items = new { type = "string" }
            },
            suggestedDurationSeconds = new
            {
                type = "integer",
                minimum = minimumDurationSeconds,
                maximum = maximumDurationSeconds
            },
            complexity = new
            {
                type = "string",
                @enum = new[] { "básico", "intermediário", "avançado" }
            },
            searchTerms = new
            {
                type = "array",
                minItems = 1,
                maxItems = 10,
                items = new { type = "string" }
            }
        }
    };

    private static string ExtractOutputText(JsonElement root)
    {
        if (root.TryGetProperty("output_text", out var direct) &&
            direct.ValueKind == JsonValueKind.String)
        {
            return direct.GetString() ?? "";
        }

        if (root.TryGetProperty("output", out var output))
        {
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("content", out var content))
                {
                    continue;
                }

                foreach (var part in content.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out var text) &&
                        text.ValueKind == JsonValueKind.String)
                    {
                        return text.GetString() ?? "";
                    }
                }
            }
        }

        throw new JsonException("A resposta não contém texto estruturado.");
    }

    private static (long Input, long Output) ReadUsage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage))
        {
            return (0, 0);
        }

        return (
            ReadLong(usage, "input_tokens"),
            ReadLong(usage, "output_tokens"));
    }

    private static long ReadLong(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        value.TryGetInt64(out var result)
            ? result
            : 0;

    private static void Validate(
        ManualContentIdeaBrief brief,
        int minimumDurationSeconds,
        int maximumDurationSeconds)
    {
        if (string.IsNullOrWhiteSpace(brief.NormalizedQuestion) ||
            string.IsNullOrWhiteSpace(brief.ProvisionalTitle) ||
            string.IsNullOrWhiteSpace(brief.Approach) ||
            string.IsNullOrWhiteSpace(brief.Hook) ||
            brief.MainPoints.Count == 0 ||
            brief.SuggestedDurationSeconds < minimumDurationSeconds ||
            brief.SuggestedDurationSeconds > maximumDurationSeconds)
        {
            throw new JsonException("O briefing não possui os campos obrigatórios.");
        }
    }
}

public sealed class FakeContentIdeaNormalizationProvider(
    IOptions<ManualContentIdeasOptions> options)
    : IContentIdeaNormalizationProvider
{
    public Task<ContentIdeaNormalizationResult> NormalizeAsync(
        ContentIdeaNormalizationRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = request.RawInput.Trim();
        var question = input.EndsWith('?')
            ? input
            : $"Como funciona {input.TrimEnd('.', '!', '?')}?";
        var approach = request.GenerateAlternativeApproach
            ? $"Explicar {input} por uma analogia diferente e concreta."
            : $"Explicar {input} de forma clara, visual e progressiva.";
        return Task.FromResult(new ContentIdeaNormalizationResult(
            new ManualContentIdeaBrief
            {
                NormalizedQuestion = question,
                ProvisionalTitle = question.TrimEnd('?'),
                Subject = input,
                Category = "Educação",
                Approach = approach,
                Hook = $"A resposta sobre {input} começa por um detalhe inesperado.",
                MainPoints = [input, "explicação", "exemplo"],
                Keywords = [input],
                SuggestedDurationSeconds = 45,
                Complexity = "básico",
                SearchTerms = [input]
            },
            "Fake",
            options.Value.Model,
            0,
            0));
    }
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Pgvector;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiEmbeddingProvider(
    HttpClient httpClient,
    IOptions<ShortsOptions> shortsOptions,
    IOptions<AiProviderOptions> aiOptions) : IEmbeddingProvider
{
    private readonly EmbeddingOptions _options =
        shortsOptions.Value.Embedding;
    private readonly string _fallbackApiKey =
        aiOptions.Value.Text.ApiKey;

    public string ProviderName => "OpenAI";

    public async Task<EmbeddingGenerationResult> GenerateAsync(
        string text,
        CancellationToken cancellationToken)
    {
        var apiKey = string.IsNullOrWhiteSpace(_options.ApiKey)
            ? _fallbackApiKey
            : _options.ApiKey;
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new ProviderException(
                "Configure Shorts:Embedding:ApiKey ou AiProviders:Text:ApiKey.");
        }

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "embeddings");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", apiKey);
        request.Content = JsonContent.Create(new
        {
            model = _options.Model,
            input = text,
            dimensions = Math.Clamp(_options.Dimensions, 1, 2_000),
            encoding_format = "float"
        });
        using var response = await httpClient.SendAsync(
            request,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ProviderException(
                "A OpenAI não conseguiu gerar o embedding da pergunta.",
                isTransient: (int)response.StatusCode >= 500 ||
                             response.StatusCode ==
                             System.Net.HttpStatusCode.TooManyRequests);
        }

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var vector = document.RootElement.GetProperty("data")[0]
            .GetProperty("embedding")
            .EnumerateArray()
            .Select(item => item.GetSingle())
            .ToArray();
        var inputTokens = document.RootElement.TryGetProperty(
                "usage",
                out var usage) &&
            usage.TryGetProperty("prompt_tokens", out var tokens)
                ? tokens.GetInt64()
                : 0;
        var cost = inputTokens / 1_000_000m *
                   _options.InputPricePerMillion;
        return new EmbeddingGenerationResult(
            ProviderName,
            _options.Model,
            new Vector(vector),
            inputTokens,
            cost);
    }
}

public sealed class FakeEmbeddingProvider(
    IOptions<ShortsOptions> shortsOptions) : IEmbeddingProvider
{
    private readonly EmbeddingOptions _options =
        shortsOptions.Value.Embedding;

    public string ProviderName => "Fake";

    public Task<EmbeddingGenerationResult> GenerateAsync(
        string text,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dimensions = Math.Clamp(_options.Dimensions, 16, 2_000);
        var values = new float[dimensions];
        foreach (var word in text.ToLowerInvariant()
                     .Split(' ', StringSplitOptions.RemoveEmptyEntries |
                                 StringSplitOptions.TrimEntries))
        {
            var hash = StringComparer.Ordinal.GetHashCode(word);
            var index = (hash & int.MaxValue) % dimensions;
            values[index] += 1;
        }

        var magnitude = Math.Sqrt(values.Sum(value => value * value));
        if (magnitude > 0)
        {
            for (var index = 0; index < values.Length; index++)
            {
                values[index] = (float)(values[index] / magnitude);
            }
        }

        return Task.FromResult(new EmbeddingGenerationResult(
            ProviderName,
            "fake-embedding",
            new Vector(values),
            Math.Max(1, text.Length / 4),
            0));
    }
}

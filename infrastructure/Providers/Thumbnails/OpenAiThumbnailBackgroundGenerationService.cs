using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class OpenAiThumbnailBackgroundGenerationService(
    HttpClient httpClient,
    IOptions<ThumbnailOptions> thumbnailOptions,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions) : IThumbnailBackgroundGenerationService
{
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly ThumbnailBackgroundOptions _options =
        thumbnailOptions.Value.Background;
    private readonly string _apiKey = ResolveApiKey(
        thumbnailOptions.Value.Background.ApiKey,
        aiOptions.Value.Text.ApiKey);
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<ThumbnailBackgroundGenerationResult> GenerateAsync(
        ThumbnailBackgroundGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var body = new
        {
            model = _options.Model,
            prompt = request.Prompt,
            size = $"{request.Width}x{request.Height}",
            quality = _options.Quality,
            output_format = "png",
            n = 1
        };

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(
                    HttpMethod.Post,
                    "images/generations");
                message.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", _apiKey);
                message.Content = JsonContent.Create(body, options: JsonOptions);
                return message;
            },
            _maxAttempts,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw CreateError(response.StatusCode);
        }

        await using var responseStream = await response.Content.ReadAsStreamAsync(
            cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        var imageData = document.RootElement
            .GetProperty("data")[0]
            .GetProperty("b64_json")
            .GetString();
        if (string.IsNullOrWhiteSpace(imageData))
        {
            throw new ProviderException(
                "A OpenAI não retornou a imagem de fundo da thumbnail.");
        }

        byte[] imageBytes;
        try
        {
            imageBytes = Convert.FromBase64String(imageData);
        }
        catch (FormatException exception)
        {
            throw new ProviderException(
                "A OpenAI retornou uma imagem de fundo inválida.",
                innerException: exception);
        }

        var requestId = response.Headers.TryGetValues(
            "x-request-id",
            out var requestIds)
            ? requestIds.FirstOrDefault()
            : null;
        return new ThumbnailBackgroundGenerationResult
        {
            ImageBytes = imageBytes,
            Provider = "OpenAI",
            Model = _options.Model,
            ExternalRequestId = requestId
        };
    }

    private static string ResolveApiKey(
        string thumbnailApiKey,
        string textApiKey)
    {
        var apiKey = string.IsNullOrWhiteSpace(thumbnailApiKey)
            ? textApiKey
            : thumbnailApiKey;
        return !string.IsNullOrWhiteSpace(apiKey)
            ? apiKey
            : throw new InvalidOperationException(
                "A chave da OpenAI para gerar thumbnails não foi configurada.");
    }

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException(
                    "Não foi possível autenticar a geração de thumbnails na OpenAI."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "A OpenAI limitou temporariamente a geração de thumbnails.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "A geração de thumbnails da OpenAI está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException(
                "A OpenAI rejeitou a geração do fundo da thumbnail.")
        };
}

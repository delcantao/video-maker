using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class StockMediaAssetDownloader(
    HttpClient httpClient,
    LocalFileStorage storage,
    IOptions<StockMediaOptions> options,
    ILogger<StockMediaAssetDownloader> logger) : IStockMediaAssetDownloader
{
    private static readonly JsonSerializerOptions ManifestJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly StockMediaOptions _options = options.Value;

    public async Task<StockMediaAsset> PrepareAsync(
        StockMediaAsset asset,
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request.ProjectId is null || request.SceneId is null)
        {
            throw new StockMediaProviderException(
                "Não foi possível determinar o destino da mídia encontrada.");
        }

        var prepared = asset;
        if (string.IsNullOrWhiteSpace(asset.LocalPath))
        {
            prepared = await DownloadAsync(asset, request, cancellationToken);
        }

        prepared = prepared with
        {
            SceneId = request.SceneId.Value.ToString(),
            StorageKey = prepared.LocalPath
        };
        var manifestPath = storage.GetSceneFile(
            request.ProjectId.Value,
            request.SceneId.Value,
            "source.json");
        await File.WriteAllTextAsync(
            storage.PrepareFile(manifestPath),
            JsonSerializer.Serialize(prepared, ManifestJsonOptions),
            cancellationToken);
        return prepared;
    }

    private async Task<StockMediaAsset> DownloadAsync(
        StockMediaAsset asset,
        StockMediaSearchRequest request,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(asset.DownloadUrl, UriKind.Absolute, out var downloadUri) ||
            downloadUri.Scheme is not ("https" or "http"))
        {
            throw new StockMediaProviderException(
                "O provedor retornou uma URL de download inválida.");
        }

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () => new HttpRequestMessage(HttpMethod.Get, downloadUri),
            maxAttempts: 3,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new StockMediaProviderException(
                "Não foi possível baixar a mídia selecionada.",
                IsRecoverable(response.StatusCode));
        }

        var contentType = response.Content.Headers.ContentType?.MediaType
            ?.ToLowerInvariant();
        var extension = GetExtension(contentType, asset.MediaType);
        var contentLength = response.Content.Headers.ContentLength;
        if (contentLength > _options.MaxDownloadBytes)
        {
            throw new StockMediaProviderException(
                "A mídia selecionada excede o tamanho máximo permitido.");
        }

        var safeProvider = SafeSegment(asset.Provider);
        var safeAssetId = SafeSegment(asset.ProviderAssetId);
        var relativePath = storage.GetSceneFile(
            request.ProjectId!.Value,
            request.SceneId!.Value,
            $"stock-{safeProvider}-{safeAssetId}{extension}");
        var partialPath = relativePath + ".part";
        var written = 0L;

        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using (var output = File.Create(storage.PrepareFile(partialPath)))
            {
                var buffer = new byte[81_920];
                while (true)
                {
                    var read = await input.ReadAsync(buffer, cancellationToken);
                    if (read == 0)
                    {
                        break;
                    }

                    written += read;
                    if (written > _options.MaxDownloadBytes)
                    {
                        throw new StockMediaProviderException(
                            "A mídia selecionada excede o tamanho máximo permitido.");
                    }

                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                await output.FlushAsync(cancellationToken);
            }

            File.Move(
                storage.GetAbsolutePath(partialPath),
                storage.PrepareFile(relativePath),
                overwrite: true);
        }
        catch
        {
            storage.Delete(partialPath);
            throw;
        }

        logger.LogInformation(
            "Stock media downloaded. Provider: {Provider}, AssetId: {AssetId}, Bytes: {Bytes}, SceneId: {SceneId}",
            asset.Provider,
            asset.ProviderAssetId,
            written,
            request.SceneId);
        return asset with
        {
            LocalPath = relativePath,
            StorageKey = relativePath,
            DownloadedAt = DateTimeOffset.UtcNow
        };
    }

    private static string GetExtension(
        string? contentType,
        StockMediaType mediaType) =>
        (contentType, mediaType) switch
        {
            ("image/jpeg", StockMediaType.Image) => ".jpg",
            ("image/png", StockMediaType.Image) => ".png",
            ("image/webp", StockMediaType.Image) => ".webp",
            ("video/mp4", StockMediaType.Video) => ".mp4",
            ("video/webm", StockMediaType.Video) => ".webm",
            ("video/quicktime", StockMediaType.Video) => ".mov",
            _ => throw new StockMediaProviderException(
                "O provedor retornou um formato de mídia não suportado.")
        };

    private static string SafeSegment(string value)
    {
        var safe = new string(
            value.ToLowerInvariant()
                .Where(character => char.IsAsciiLetterOrDigit(character) || character == '-')
                .Take(80)
                .ToArray());
        return string.IsNullOrWhiteSpace(safe) ? "asset" : safe;
    }

    private static bool IsRecoverable(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.TooManyRequests ||
        (int)statusCode >= 500;
}

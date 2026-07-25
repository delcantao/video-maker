using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class PexelsStockMediaProvider(
    HttpClient httpClient,
    IOptions<PexelsOptions> options) : IStockMediaProvider
{
    private const string LicenseUrl = "https://www.pexels.com/legal-pages/license/";
    private readonly PexelsOptions _options = options.Value;

    public string Name => "Pexels";

    public async Task<StockMediaSearchResult> SearchAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return Empty();
        }

        var mediaType = request.PreferredType ?? StockMediaType.Video;
        var endpoint = mediaType == StockMediaType.Video
            ? "v1/videos/search"
            : "v1/search";
        var query = new List<string>
        {
            $"query={Uri.EscapeDataString(request.Query)}",
            $"per_page={Math.Clamp(request.MaxResults, 1, 80)}"
        };
        var orientation = ToPexelsOrientation(request.Orientation);
        if (orientation is not null)
        {
            query.Add($"orientation={orientation}");
        }

        if (mediaType == StockMediaType.Video)
        {
            query.Add("max_duration=30");
        }

        var uri = BuildUri(endpoint + "?" + string.Join('&', query));
        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Get, uri);
                message.Headers.TryAddWithoutValidation("Authorization", _options.ApiKey);
                return message;
            },
            maxAttempts: 3,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateError(response.StatusCode);
        }

        try
        {
            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            var assets = mediaType == StockMediaType.Video
                ? ParseVideos(document.RootElement, request)
                : ParsePhotos(document.RootElement, request);
            return new StockMediaSearchResult
            {
                Provider = Name,
                Assets = assets
            };
        }
        catch (JsonException exception)
        {
            throw new StockMediaProviderException(
                "O Pexels retornou uma resposta inválida.",
                innerException: exception);
        }
    }

    private IReadOnlyList<StockMediaAsset> ParsePhotos(
        JsonElement root,
        StockMediaSearchRequest request)
    {
        if (!root.TryGetProperty("photos", out var photos) ||
            photos.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var retrievedAt = DateTimeOffset.UtcNow;
        var results = new List<StockMediaAsset>();
        var rank = 0;
        foreach (var photo in photos.EnumerateArray())
        {
            rank++;
            var id = GetId(photo);
            var sourceUrl = GetString(photo, "url");
            var width = GetInt(photo, "width");
            var height = GetInt(photo, "height");
            if (id is null ||
                sourceUrl is null ||
                !photo.TryGetProperty("src", out var sources))
            {
                continue;
            }

            var downloadUrl =
                GetString(sources, "large2x") ??
                GetString(sources, "original");
            if (!IsHttpUrl(sourceUrl) || !IsHttpUrl(downloadUrl))
            {
                continue;
            }

            results.Add(new StockMediaAsset
            {
                Provider = Name,
                ProviderAssetId = id,
                MediaType = StockMediaType.Image,
                SourceUrl = sourceUrl,
                DownloadUrl = downloadUrl!,
                PreviewUrl =
                    GetString(sources, "medium") ??
                    GetString(sources, "tiny"),
                AuthorName = GetString(photo, "photographer"),
                AuthorUrl = GetString(photo, "photographer_url"),
                LicenseName = "Pexels License",
                LicenseUrl = LicenseUrl,
                Width = width,
                Height = height,
                SearchQuery = request.Query,
                Rank = rank,
                RetrievedAt = retrievedAt
            });
        }

        return results;
    }

    private IReadOnlyList<StockMediaAsset> ParseVideos(
        JsonElement root,
        StockMediaSearchRequest request)
    {
        if (!root.TryGetProperty("videos", out var videos) ||
            videos.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var retrievedAt = DateTimeOffset.UtcNow;
        var results = new List<StockMediaAsset>();
        var rank = 0;
        foreach (var video in videos.EnumerateArray())
        {
            rank++;
            var id = GetId(video);
            var sourceUrl = GetString(video, "url");
            if (id is null ||
                !IsHttpUrl(sourceUrl) ||
                !video.TryGetProperty("video_files", out var files))
            {
                continue;
            }

            var selectedFile = SelectVideoFile(files, request.Orientation);
            if (selectedFile is null)
            {
                continue;
            }

            string? authorName = null;
            string? authorUrl = null;
            if (video.TryGetProperty("user", out var user))
            {
                authorName = GetString(user, "name");
                authorUrl = GetString(user, "url");
            }

            results.Add(new StockMediaAsset
            {
                Provider = Name,
                ProviderAssetId = id,
                MediaType = StockMediaType.Video,
                SourceUrl = sourceUrl!,
                DownloadUrl = selectedFile.Value.Url,
                PreviewUrl = GetString(video, "image"),
                AuthorName = authorName,
                AuthorUrl = authorUrl,
                LicenseName = "Pexels License",
                LicenseUrl = LicenseUrl,
                Width = selectedFile.Value.Width,
                Height = selectedFile.Value.Height,
                Duration = TimeSpan.FromSeconds(
                    Math.Max(0, GetInt(video, "duration") ?? 0)),
                SearchQuery = request.Query,
                Rank = rank,
                RetrievedAt = retrievedAt
            });
        }

        return results;
    }

    private static (string Url, int Width, int Height)? SelectVideoFile(
        JsonElement files,
        string? orientation)
    {
        if (files.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var targetRatio = StockMediaQuery.TargetRatio(orientation);
        var candidates = files
            .EnumerateArray()
            .Where(file =>
                GetString(file, "file_type") == "video/mp4" &&
                IsHttpUrl(GetString(file, "link")))
            .Select(file => (
                Url: GetString(file, "link")!,
                Width: GetInt(file, "width") ?? 0,
                Height: GetInt(file, "height") ?? 0))
            .Where(file => file.Width > 0 && file.Height > 0)
            .OrderBy(file => Math.Abs(file.Width / (double)file.Height - targetRatio))
            .ThenBy(file => file.Width >= 1_280 || file.Height >= 1_280 ? 0 : 1)
            .ThenBy(file => Math.Abs((file.Width * file.Height) - (1_920 * 1_080)))
            .ToArray();
        return candidates.Length == 0 ? null : candidates[0];
    }

    private Uri BuildUri(string relativePath)
    {
        if (!Uri.TryCreate(
                _options.BaseUrl.TrimEnd('/') + "/",
                UriKind.Absolute,
                out var baseUri))
        {
            throw new StockMediaProviderException(
                "A URL base do Pexels é inválida.",
                isRecoverable: false);
        }

        return new Uri(baseUri, relativePath);
    }

    private StockMediaSearchResult Empty() => new()
    {
        Provider = Name,
        Assets = []
    };

    private static string? ToPexelsOrientation(string? orientation) =>
        StockMediaQuery.NormalizeOrientation(orientation) switch
        {
            "vertical" => "portrait",
            "horizontal" => "landscape",
            _ => null
        };

    private static StockMediaProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new StockMediaProviderException(
                    "Não foi possível autenticar no Pexels.",
                    isRecoverable: false),
            HttpStatusCode.TooManyRequests =>
                new StockMediaProviderException(
                    "O Pexels limitou temporariamente as buscas."),
            _ when (int)statusCode >= 500 =>
                new StockMediaProviderException(
                    "O Pexels está temporariamente indisponível."),
            _ => new StockMediaProviderException(
                "O Pexels rejeitou a busca de mídia.",
                isRecoverable: false)
        };

    private static bool IsHttpUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        uri.Scheme is "https" or "http";

    private static string? GetId(JsonElement element)
    {
        if (!element.TryGetProperty("id", out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.GetInt64().ToString(),
            JsonValueKind.String => value.GetString(),
            _ => null
        };
    }

    private static string? GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? GetInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.Number &&
        value.TryGetInt32(out var result)
            ? result
            : null;
}

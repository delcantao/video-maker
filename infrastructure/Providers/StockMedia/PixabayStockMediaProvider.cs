using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class PixabayStockMediaProvider(
    HttpClient httpClient,
    IOptions<PixabayOptions> options) : IStockMediaProvider
{
    private const string LicenseUrl =
        "https://pixabay.com/service/license-summary/";
    private readonly PixabayOptions _options = options.Value;

    public string Name => "Pixabay";

    public async Task<StockMediaSearchResult> SearchAsync(
        StockMediaSearchRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return Empty();
        }

        var mediaType = request.PreferredType ?? StockMediaType.Video;
        var endpoint = mediaType == StockMediaType.Video ? "videos/" : "";
        var query = new List<string>
        {
            $"key={Uri.EscapeDataString(_options.ApiKey)}",
            $"q={Uri.EscapeDataString(request.Query)}",
            "lang=en",
            "safesearch=true",
            "order=popular",
            $"per_page={Math.Clamp(request.MaxResults, 3, 200)}"
        };
        var orientation = ToPixabayOrientation(request.Orientation);
        if (orientation is not null && mediaType == StockMediaType.Image)
        {
            query.Add($"orientation={orientation}");
        }

        if (mediaType == StockMediaType.Image)
        {
            query.Add("image_type=photo");
        }
        else
        {
            query.Add("video_type=film");
        }

        var uri = BuildUri(endpoint + "?" + string.Join('&', query));
        using var response = await HttpRetry.SendAsync(
            httpClient,
            () => new HttpRequestMessage(HttpMethod.Get, uri),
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
                : ParseImages(document.RootElement, request);
            return new StockMediaSearchResult
            {
                Provider = Name,
                Assets = assets
            };
        }
        catch (JsonException exception)
        {
            throw new StockMediaProviderException(
                "O Pixabay retornou uma resposta inválida.",
                innerException: exception);
        }
    }

    private IReadOnlyList<StockMediaAsset> ParseImages(
        JsonElement root,
        StockMediaSearchRequest request)
    {
        if (!root.TryGetProperty("hits", out var hits) ||
            hits.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var retrievedAt = DateTimeOffset.UtcNow;
        var results = new List<StockMediaAsset>();
        var rank = 0;
        foreach (var image in hits.EnumerateArray())
        {
            rank++;
            var id = GetId(image);
            var sourceUrl = GetString(image, "pageURL");
            var downloadUrl =
                GetString(image, "largeImageURL") ??
                GetString(image, "webformatURL");
            if (id is null || !IsHttpUrl(sourceUrl) || !IsHttpUrl(downloadUrl))
            {
                continue;
            }

            var authorName = GetString(image, "user");
            var authorId = GetInt(image, "user_id");
            results.Add(new StockMediaAsset
            {
                Provider = Name,
                ProviderAssetId = id,
                MediaType = StockMediaType.Image,
                SourceUrl = sourceUrl!,
                DownloadUrl = downloadUrl!,
                PreviewUrl = GetString(image, "previewURL"),
                AuthorName = authorName,
                AuthorUrl = CreateAuthorUrl(authorName, authorId),
                LicenseName = "Pixabay Content License",
                LicenseUrl = LicenseUrl,
                Width =
                    GetInt(image, "imageWidth") ??
                    GetInt(image, "webformatWidth"),
                Height =
                    GetInt(image, "imageHeight") ??
                    GetInt(image, "webformatHeight"),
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
        if (!root.TryGetProperty("hits", out var hits) ||
            hits.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var retrievedAt = DateTimeOffset.UtcNow;
        var results = new List<StockMediaAsset>();
        var rank = 0;
        foreach (var video in hits.EnumerateArray())
        {
            rank++;
            var id = GetId(video);
            var sourceUrl = GetString(video, "pageURL");
            if (id is null ||
                !IsHttpUrl(sourceUrl) ||
                !video.TryGetProperty("videos", out var versions))
            {
                continue;
            }

            var selectedFile = SelectVideoFile(versions, request.Orientation);
            if (selectedFile is null)
            {
                continue;
            }

            var authorName = GetString(video, "user");
            var authorId = GetInt(video, "user_id");
            results.Add(new StockMediaAsset
            {
                Provider = Name,
                ProviderAssetId = id,
                MediaType = StockMediaType.Video,
                SourceUrl = sourceUrl!,
                DownloadUrl = selectedFile.Value.Url,
                PreviewUrl = selectedFile.Value.Thumbnail,
                AuthorName = authorName,
                AuthorUrl = CreateAuthorUrl(authorName, authorId),
                LicenseName = "Pixabay Content License",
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

    private static (string Url, string? Thumbnail, int Width, int Height)?
        SelectVideoFile(JsonElement versions, string? orientation)
    {
        if (versions.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var targetRatio = StockMediaQuery.TargetRatio(orientation);
        var candidates = versions
            .EnumerateObject()
            .Select(property => property.Value)
            .Where(version => IsHttpUrl(GetString(version, "url")))
            .Select(version => (
                Url: GetString(version, "url")!,
                Thumbnail: GetString(version, "thumbnail"),
                Width: GetInt(version, "width") ?? 0,
                Height: GetInt(version, "height") ?? 0))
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
                "A URL base do Pixabay é inválida.",
                isRecoverable: false);
        }

        return new Uri(baseUri, relativePath);
    }

    private StockMediaSearchResult Empty() => new()
    {
        Provider = Name,
        Assets = []
    };

    private static string? ToPixabayOrientation(string? orientation) =>
        StockMediaQuery.NormalizeOrientation(orientation) switch
        {
            "vertical" => "vertical",
            "horizontal" => "horizontal",
            _ => null
        };

    private static string? CreateAuthorUrl(string? authorName, int? authorId)
    {
        if (string.IsNullOrWhiteSpace(authorName) || authorId is null)
        {
            return null;
        }

        return
            $"https://pixabay.com/users/{Uri.EscapeDataString(authorName)}-{authorId.Value}/";
    }

    private static StockMediaProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new StockMediaProviderException(
                    "Não foi possível autenticar no Pixabay.",
                    isRecoverable: false),
            HttpStatusCode.TooManyRequests =>
                new StockMediaProviderException(
                    "O Pixabay limitou temporariamente as buscas."),
            _ when (int)statusCode >= 500 =>
                new StockMediaProviderException(
                    "O Pixabay está temporariamente indisponível."),
            _ => new StockMediaProviderException(
                "O Pixabay rejeitou a busca de mídia.",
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

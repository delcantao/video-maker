using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Infrastructure;

public sealed class YouTubeService(
    HttpClient httpClient,
    VideoMakerDbContext db,
    LocalFileStorage storage,
    IDataProtectionProvider dataProtectionProvider,
    IOptions<YouTubeOptions> options,
    ILogger<YouTubeService> logger) : IYouTubeService, IYouTubeAccessTokenProvider
{
    public const string UploadScope =
        "https://www.googleapis.com/auth/youtube.upload";
    public const string ReadScope =
        "https://www.googleapis.com/auth/youtube.readonly";
    public const string CommentsScope =
        "https://www.googleapis.com/auth/youtube.force-ssl";
    public static string RequiredScopes =>
        $"{UploadScope} {ReadScope} {CommentsScope}";
    private const int MaximumThumbnailBytes = 2 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private readonly YouTubeOptions _options = options.Value;
    private readonly IDataProtector _tokenProtector =
        dataProtectionProvider.CreateProtector(
            "VideoMaker.YouTube.OAuthTokens.v1");

    public bool IsConfigured =>
        _options.Enabled &&
        !string.IsNullOrWhiteSpace(_options.ClientId) &&
        !string.IsNullOrWhiteSpace(_options.ClientSecret) &&
        Uri.TryCreate(_options.RedirectUri, UriKind.Absolute, out _);

    public string CreateAuthorizationUrl(string state)
    {
        EnsureConfigured();
        var query = QueryString.Create(
        new KeyValuePair<string, string?>[]
        {
            new("client_id", _options.ClientId),
            new("redirect_uri", _options.RedirectUri),
            new("response_type", "code"),
            new("scope", RequiredScopes),
            new("access_type", "offline"),
            new("include_granted_scopes", "true"),
            new("prompt", "consent select_account"),
            new("state", state)
        });
        return $"https://accounts.google.com/o/oauth2/v2/auth{query}";
    }

    public async Task CompleteAuthorizationAsync(
        string authorizationCode,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        using var response = await httpClient.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["code"] = authorizationCode,
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["redirect_uri"] = _options.RedirectUri,
                ["grant_type"] = "authorization_code"
            }),
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateOAuthError(response.StatusCode);
        }

        var token = await ReadTokenAsync(response, cancellationToken);
        var credential = await db.YouTubeCredentials
            .OrderByDescending(item => item.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (credential is null)
        {
            credential = new YouTubeCredential();
            db.YouTubeCredentials.Add(credential);
        }

        credential.ProtectedAccessToken = _tokenProtector.Protect(
            token.AccessToken);
        if (!string.IsNullOrWhiteSpace(token.RefreshToken))
        {
            credential.ProtectedRefreshToken = _tokenProtector.Protect(
                token.RefreshToken);
        }

        if (string.IsNullOrWhiteSpace(credential.ProtectedRefreshToken))
        {
            throw new ProviderException(
                "O Google não forneceu um token de renovação. Reconecte a conta e aceite o acesso offline.");
        }

        credential.AccessTokenExpiresAt =
            DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, token.ExpiresIn));
        credential.Scope = token.Scope ?? RequiredScopes;
        credential.TokenType = token.TokenType ?? "Bearer";
        if (HasScope(credential.Scope, ReadScope))
        {
            try
            {
                var channel = await FetchConnectedChannelAsync(
                    token.AccessToken,
                    cancellationToken);
                if (channel is not null)
                {
                    ApplyChannel(credential, channel);
                }
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "O OAuth foi concluído, mas o canal conectado não pôde ser identificado.");
            }
        }

        credential.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> IsConnectedAsync(
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return false;
        }

        return await db.YouTubeCredentials
            .AsNoTracking()
            .AnyAsync(
                credential =>
                    credential.ProtectedRefreshToken != null ||
                    credential.AccessTokenExpiresAt > DateTimeOffset.UtcNow,
                cancellationToken);
    }

    public Task<bool> HasUploadPermissionAsync(
        CancellationToken cancellationToken) =>
        HasScopeAsync(UploadScope, cancellationToken);

    public Task<bool> HasCommentsPermissionAsync(
        CancellationToken cancellationToken) =>
        HasScopeAsync(CommentsScope, cancellationToken);

    public async Task<YouTubeConnectedAccount?> GetConnectedAccountAsync(
        CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            return null;
        }

        var credential = await db.YouTubeCredentials
            .OrderByDescending(item => item.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        if (credential is null)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(credential.ChannelId) &&
            !string.IsNullOrWhiteSpace(credential.ChannelTitle))
        {
            return ToConnectedAccount(credential, requiresReconnect: false);
        }

        if (!HasScope(credential.Scope, ReadScope))
        {
            return ToConnectedAccount(credential, requiresReconnect: true);
        }

        try
        {
            var accessToken = await GetAccessTokenAsync(cancellationToken);
            var channel = await FetchConnectedChannelAsync(
                accessToken,
                cancellationToken);
            if (channel is null)
            {
                return ToConnectedAccount(
                    credential,
                    requiresReconnect: true);
            }

            ApplyChannel(credential, channel);
            credential.UpdatedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(cancellationToken);
            return ToConnectedAccount(credential, requiresReconnect: false);
        }
        catch (OperationCanceledException) when (
            cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                exception,
                "Não foi possível identificar o canal conectado ao YouTube.");
            return ToConnectedAccount(credential, requiresReconnect: true);
        }
    }

    public async Task<YouTubePublishResult> PublishAsync(
        YouTubePublishRequest request,
        CancellationToken cancellationToken)
    {
        EnsureConfigured();
        var accessToken = await GetAccessTokenAsync(cancellationToken);
        var videoId = request.ExistingVideoId;
        var uploadedAt = DateTimeOffset.UtcNow;

        if (string.IsNullOrWhiteSpace(videoId))
        {
            var absoluteVideoPath = storage.GetAbsolutePath(request.VideoFilePath);
            if (!File.Exists(absoluteVideoPath))
            {
                throw new ProviderException(
                    "O arquivo final do vídeo não foi encontrado para envio ao YouTube.");
            }

            videoId = await UploadVideoAsync(
                accessToken,
                request.Title,
                request.Description,
                absoluteVideoPath,
                cancellationToken);
            await PersistVideoIdAsync(
                request.ProjectId,
                videoId,
                uploadedAt,
                cancellationToken);
        }

        var thumbnailUploaded = false;
        string? warning = null;
        if (!string.IsNullOrWhiteSpace(request.ThumbnailFilePath))
        {
            try
            {
                var absoluteThumbnailPath = storage.GetAbsolutePath(
                    request.ThumbnailFilePath);
                if (File.Exists(absoluteThumbnailPath))
                {
                    await UploadThumbnailAsync(
                        accessToken,
                        videoId,
                        absoluteThumbnailPath,
                        cancellationToken);
                    thumbnailUploaded = true;
                }
                else
                {
                    warning =
                        "O vídeo foi enviado, mas a thumbnail local não foi encontrada.";
                }
            }
            catch (OperationCanceledException) when (
                cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ProviderException exception)
            {
                logger.LogWarning(
                    exception,
                    "Vídeo {VideoId} enviado, mas a thumbnail não pôde ser aplicada.",
                    videoId);
                warning = exception.UserMessage;
            }
            catch (Exception exception)
            {
                logger.LogWarning(
                    exception,
                    "Vídeo {VideoId} enviado, mas a thumbnail não pôde ser aplicada.",
                    videoId);
                warning =
                    "O vídeo foi enviado, mas o YouTube não aceitou a thumbnail customizada.";
            }
        }

        await PersistThumbnailOutcomeAsync(
            request.ProjectId,
            thumbnailUploaded,
            warning,
            cancellationToken);
        return new YouTubePublishResult
        {
            VideoId = videoId,
            VideoUrl = $"https://youtu.be/{videoId}",
            UploadedAt = uploadedAt,
            ThumbnailUploaded = thumbnailUploaded,
            Warning = warning
        };
    }

    public async Task<string> GetAccessTokenAsync(
        CancellationToken cancellationToken)
    {
        var credential = await db.YouTubeCredentials
            .OrderByDescending(item => item.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new ProviderException(
                "Conecte uma conta do YouTube antes de publicar.");

        if (credential.AccessTokenExpiresAt >
            DateTimeOffset.UtcNow.AddMinutes(2))
        {
            return UnprotectToken(
                credential.ProtectedAccessToken,
                "A conexão com o YouTube não pôde ser lida. Reconecte a conta.");
        }

        if (string.IsNullOrWhiteSpace(credential.ProtectedRefreshToken))
        {
            throw new ProviderException(
                "A conexão com o YouTube expirou. Reconecte a conta.");
        }

        var refreshToken = UnprotectToken(
            credential.ProtectedRefreshToken,
            "A conexão com o YouTube não pôde ser renovada. Reconecte a conta.");
        using var response = await httpClient.PostAsync(
            "https://oauth2.googleapis.com/token",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["client_id"] = _options.ClientId,
                ["client_secret"] = _options.ClientSecret,
                ["refresh_token"] = refreshToken,
                ["grant_type"] = "refresh_token"
            }),
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw CreateOAuthError(response.StatusCode);
        }

        var token = await ReadTokenAsync(response, cancellationToken);
        credential.ProtectedAccessToken = _tokenProtector.Protect(
            token.AccessToken);
        credential.AccessTokenExpiresAt =
            DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, token.ExpiresIn));
        credential.Scope = token.Scope ?? credential.Scope;
        credential.TokenType = token.TokenType ?? credential.TokenType;
        credential.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return token.AccessToken;
    }

    public async Task<bool> HasScopeAsync(
        string scope,
        CancellationToken cancellationToken)
    {
        var grantedScopes = await db.YouTubeCredentials
            .AsNoTracking()
            .OrderByDescending(item => item.UpdatedAt)
            .Select(item => item.Scope)
            .FirstOrDefaultAsync(cancellationToken);
        return !string.IsNullOrWhiteSpace(grantedScopes) &&
               HasScope(grantedScopes, scope);
    }

    private async Task<YouTubeConnectedAccount?> FetchConnectedChannelAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://www.googleapis.com/youtube/v3/channels" +
            "?part=snippet&mine=true");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning(
                "O YouTube não retornou a identidade do canal. Status {StatusCode}.",
                response.StatusCode);
            return null;
        }

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        var payload = await JsonSerializer.DeserializeAsync<ChannelListResponse>(
            stream,
            JsonOptions,
            cancellationToken);
        var channel = payload?.Items.FirstOrDefault();
        if (channel is null ||
            string.IsNullOrWhiteSpace(channel.Id) ||
            string.IsNullOrWhiteSpace(channel.Snippet?.Title))
        {
            return null;
        }

        var thumbnailUrl =
            channel.Snippet.Thumbnails?.High?.Url ??
            channel.Snippet.Thumbnails?.Medium?.Url ??
            channel.Snippet.Thumbnails?.Default?.Url;
        return new YouTubeConnectedAccount(
            channel.Id,
            channel.Snippet.Title,
            thumbnailUrl,
            RequiresReconnect: false);
    }

    private static void ApplyChannel(
        YouTubeCredential credential,
        YouTubeConnectedAccount channel)
    {
        credential.ChannelId = channel.ChannelId;
        credential.ChannelTitle = channel.ChannelTitle;
        credential.ChannelThumbnailUrl = channel.ThumbnailUrl;
    }

    private static YouTubeConnectedAccount ToConnectedAccount(
        YouTubeCredential credential,
        bool requiresReconnect) =>
        new(
            credential.ChannelId,
            credential.ChannelTitle,
            credential.ChannelThumbnailUrl,
            requiresReconnect);

    private static bool HasScope(string? grantedScopes, string scope) =>
        !string.IsNullOrWhiteSpace(grantedScopes) &&
        grantedScopes.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries |
                StringSplitOptions.TrimEntries)
            .Contains(scope, StringComparer.Ordinal);

    private async Task<string> UploadVideoAsync(
        string accessToken,
        string title,
        string description,
        string absoluteVideoPath,
        CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(absoluteVideoPath);
        var metadata = new
        {
            snippet = new
            {
                title = Truncate(title, 100),
                description = Truncate(description, 5_000),
                categoryId = _options.CategoryId
            },
            status = new
            {
                privacyStatus = _options.PrivacyStatus,
                containsSyntheticMedia = _options.ContainsSyntheticMedia
            }
        };

        using var startRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "https://www.googleapis.com/upload/youtube/v3/videos" +
            "?uploadType=resumable&part=snippet,status");
        startRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        startRequest.Headers.TryAddWithoutValidation(
            "X-Upload-Content-Length",
            fileInfo.Length.ToString(System.Globalization.CultureInfo.InvariantCulture));
        startRequest.Headers.TryAddWithoutValidation(
            "X-Upload-Content-Type",
            "video/mp4");
        startRequest.Content = JsonContent.Create(metadata, options: JsonOptions);

        using var startResponse = await httpClient.SendAsync(
            startRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!startResponse.IsSuccessStatusCode)
        {
            throw CreateApiError(
                startResponse.StatusCode,
                "O YouTube recusou o início do upload.");
        }

        var uploadUri = startResponse.Headers.Location
            ?? throw new ProviderException(
                "O YouTube não retornou a sessão de upload.");
        await using var videoStream = File.OpenRead(absoluteVideoPath);
        using var uploadRequest = new HttpRequestMessage(HttpMethod.Put, uploadUri);
        uploadRequest.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        uploadRequest.Content = new StreamContent(videoStream);
        uploadRequest.Content.Headers.ContentType =
            new MediaTypeHeaderValue("video/mp4");
        uploadRequest.Content.Headers.ContentLength = fileInfo.Length;

        using var uploadResponse = await httpClient.SendAsync(
            uploadRequest,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!uploadResponse.IsSuccessStatusCode)
        {
            throw CreateApiError(
                uploadResponse.StatusCode,
                "O YouTube não concluiu o upload do vídeo.");
        }

        await using var responseStream =
            await uploadResponse.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        if (!document.RootElement.TryGetProperty("id", out var idElement) ||
            string.IsNullOrWhiteSpace(idElement.GetString()))
        {
            throw new ProviderException(
                "O YouTube concluiu o upload sem retornar o identificador do vídeo.");
        }

        return idElement.GetString()!;
    }

    private async Task UploadThumbnailAsync(
        string accessToken,
        string videoId,
        string absoluteThumbnailPath,
        CancellationToken cancellationToken)
    {
        var imageBytes = await CreateYouTubeThumbnailAsync(
            absoluteThumbnailPath,
            cancellationToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://www.googleapis.com/upload/youtube/v3/thumbnails/set" +
            $"?videoId={Uri.EscapeDataString(videoId)}");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        request.Content = new ByteArrayContent(imageBytes);
        request.Content.Headers.ContentType =
            new MediaTypeHeaderValue("image/jpeg");

        using var response = await httpClient.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateThumbnailApiErrorAsync(
                response,
                cancellationToken);
        }
    }

    private async Task<ProviderException> CreateThumbnailApiErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var apiError = await ReadApiErrorAsync(
            response,
            cancellationToken);
        logger.LogWarning(
            "O YouTube recusou a thumbnail. Status={StatusCode}, Reason={Reason}, ProviderMessage={ProviderMessage}.",
            response.StatusCode,
            apiError.Reason ?? "unknown",
            apiError.Message ?? "not provided");

        var message = apiError.Reason switch
        {
            "invalidImage" =>
                "O vídeo foi enviado, mas o YouTube considerou a imagem da thumbnail inválida. Gere a thumbnail novamente e tente aplicá-la.",
            "mediaBodyRequired" =>
                "O vídeo foi enviado, mas o YouTube não recebeu os bytes da thumbnail. Tente aplicá-la novamente.",
            "videoNotFound" =>
                "O vídeo foi enviado, mas o YouTube não o encontrou para aplicar a thumbnail. Confirme que o canal conectado é o proprietário do vídeo.",
            "uploadRateLimitExceeded" =>
                "O vídeo foi enviado, mas o canal atingiu o limite recente de thumbnails personalizadas. Aguarde até 24 horas e use “Reenviar thumbnail”; não é necessário renderizar novamente.",
            "quotaExceeded" or
                "dailyLimitExceeded" or
                "dailyLimitExceededUnreg" =>
                "O vídeo foi enviado, mas a quota da YouTube Data API não permite aplicar a thumbnail agora. Revise a quota no Google Cloud e depois use “Reenviar thumbnail”.",
            "insufficientPermissions" or
                "authError" or
                "invalidCredentials" =>
                "O vídeo foi enviado, mas a autorização não permite aplicar a thumbnail. Reconecte a conta do YouTube e tente novamente.",
            "forbidden" =>
                "O vídeo foi enviado, mas o canal não está habilitado para thumbnails personalizadas, perdeu essa permissão ou não é proprietário do vídeo. No YouTube Studio, abra Configurações > Canal > Qualificação para recursos e habilite Recursos intermediários (verificação por telefone). Depois use “Reenviar thumbnail”; não é necessário renderizar nem enviar o vídeo novamente.",
            _ when response.StatusCode == HttpStatusCode.Unauthorized =>
                "O vídeo foi enviado, mas a autorização do YouTube expirou. Reconecte a conta e use “Reenviar thumbnail”.",
            _ when response.StatusCode == HttpStatusCode.TooManyRequests =>
                "O vídeo foi enviado, mas o YouTube limitou temporariamente o envio de thumbnails. Aguarde e use “Reenviar thumbnail”.",
            _ when !string.IsNullOrWhiteSpace(apiError.Message) =>
                $"O vídeo foi enviado, mas o YouTube recusou a thumbnail: {apiError.Message}",
            _ =>
                "O vídeo foi enviado, mas o YouTube recusou a thumbnail customizada."
        };
        return new ProviderException(
            message,
            isTransient:
                response.StatusCode == HttpStatusCode.TooManyRequests ||
                (int)response.StatusCode >= 500);
    }

    private static async Task<YouTubeApiError> ReadApiErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            if (!document.RootElement.TryGetProperty(
                    "error",
                    out var error))
            {
                return new YouTubeApiError(null, null);
            }

            var message = error.TryGetProperty(
                "message",
                out var messageElement)
                ? messageElement.GetString()
                : null;
            string? reason = null;
            if (error.TryGetProperty("errors", out var errors) &&
                errors.ValueKind == JsonValueKind.Array &&
                errors.GetArrayLength() > 0 &&
                errors[0].TryGetProperty(
                    "reason",
                    out var reasonElement))
            {
                reason = reasonElement.GetString();
            }

            return new YouTubeApiError(reason, message);
        }
        catch (JsonException)
        {
            return new YouTubeApiError(null, null);
        }
        catch (InvalidOperationException)
        {
            return new YouTubeApiError(null, null);
        }
    }

    private static async Task<byte[]> CreateYouTubeThumbnailAsync(
        string absolutePath,
        CancellationToken cancellationToken)
    {
        using var original = await Image.LoadAsync(
            absolutePath,
            cancellationToken);
        foreach (var maximumWidth in new[] { 1280, 1120, 960, 800 })
        {
            using var candidate = original.Clone(context =>
            {
                if (original.Width > maximumWidth)
                {
                    context.Resize(new ResizeOptions
                    {
                        Size = new Size(maximumWidth, maximumWidth),
                        Mode = ResizeMode.Max
                    });
                }
            });
            foreach (var quality in new[] { 90, 82, 74, 66, 58 })
            {
                await using var output = new MemoryStream();
                await candidate.SaveAsJpegAsync(
                    output,
                    new JpegEncoder { Quality = quality },
                    cancellationToken);
                if (output.Length <= MaximumThumbnailBytes)
                {
                    return output.ToArray();
                }
            }
        }

        throw new ProviderException(
            "Não foi possível reduzir a thumbnail para o limite de 2 MB do YouTube.");
    }

    private async Task PersistVideoIdAsync(
        Guid projectId,
        string videoId,
        DateTimeOffset uploadedAt,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleAsync(
            item => item.Id == projectId,
            cancellationToken);
        project.YouTubeVideoId = videoId;
        project.YouTubeUrl = $"https://youtu.be/{videoId}";
        project.YouTubeUploadedAt = uploadedAt;
        project.YouTubeUploadWarning = null;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task PersistThumbnailOutcomeAsync(
        Guid projectId,
        bool thumbnailUploaded,
        string? warning,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleAsync(
            item => item.Id == projectId,
            cancellationToken);
        project.YouTubeThumbnailUploaded = thumbnailUploaded;
        project.YouTubeUploadWarning = warning;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<TokenResponse> ReadTokenAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(
            cancellationToken);
        var token = await JsonSerializer.DeserializeAsync<TokenResponse>(
            stream,
            JsonOptions,
            cancellationToken);
        return token is not null && !string.IsNullOrWhiteSpace(token.AccessToken)
            ? token
            : throw new ProviderException(
                "O Google não retornou um token OAuth válido.");
    }

    private string UnprotectToken(string value, string errorMessage)
    {
        try
        {
            return _tokenProtector.Unprotect(value);
        }
        catch (Exception exception)
        {
            throw new ProviderException(
                errorMessage,
                innerException: exception);
        }
    }

    private void EnsureConfigured()
    {
        if (!IsConfigured)
        {
            throw new ProviderException(
                "Configure YouTube:ClientId, YouTube:ClientSecret e YouTube:RedirectUri antes de conectar.");
        }
    }

    private static ProviderException CreateOAuthError(HttpStatusCode statusCode) =>
        new(
            statusCode is HttpStatusCode.BadRequest or
                HttpStatusCode.Unauthorized or
                HttpStatusCode.Forbidden
                ? "A autorização do YouTube expirou ou foi recusada. Reconecte a conta."
                : "O OAuth do YouTube está temporariamente indisponível.",
            isTransient: (int)statusCode >= 500 ||
                         statusCode == HttpStatusCode.TooManyRequests);

    private static ProviderException CreateApiError(
        HttpStatusCode statusCode,
        string message) =>
        new(
            statusCode switch
            {
                HttpStatusCode.Unauthorized =>
                    "A autorização do YouTube expirou. Reconecte a conta.",
                HttpStatusCode.Forbidden =>
                    "A conta conectada não tem permissão ou quota para concluir esta operação no YouTube.",
                HttpStatusCode.TooManyRequests =>
                    "O YouTube limitou temporariamente os uploads.",
                _ => message
            },
            isTransient: statusCode == HttpStatusCode.TooManyRequests ||
                         (int)statusCode >= 500);

    private static string Truncate(string value, int maximumLength)
    {
        var normalized = string.IsNullOrWhiteSpace(value)
            ? "Vídeo educativo"
            : value.Trim();
        return normalized.Length <= maximumLength
            ? normalized
            : normalized[..maximumLength].TrimEnd();
    }

    private sealed class TokenResponse
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; set; } = "";

        [JsonPropertyName("expires_in")]
        public int ExpiresIn { get; set; }

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; set; }

        [JsonPropertyName("scope")]
        public string? Scope { get; set; }

        [JsonPropertyName("token_type")]
        public string? TokenType { get; set; }
    }

    private sealed class ChannelListResponse
    {
        public List<ChannelResource> Items { get; set; } = [];
    }

    private sealed class ChannelResource
    {
        public string Id { get; set; } = "";
        public ChannelSnippet? Snippet { get; set; }
    }

    private sealed class ChannelSnippet
    {
        public string Title { get; set; } = "";
        public ChannelThumbnails? Thumbnails { get; set; }
    }

    private sealed class ChannelThumbnails
    {
        public ChannelThumbnail? Default { get; set; }
        public ChannelThumbnail? Medium { get; set; }
        public ChannelThumbnail? High { get; set; }
    }

    private sealed class ChannelThumbnail
    {
        public string? Url { get; set; }
    }

    private sealed record YouTubeApiError(
        string? Reason,
        string? Message);
}

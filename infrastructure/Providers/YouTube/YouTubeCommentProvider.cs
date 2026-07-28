using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public sealed class YouTubeCommentProvider(
    HttpClient httpClient,
    IYouTubeAccessTokenProvider tokens,
    IOptions<YouTubeOptions> youTubeOptions,
    IOptions<ShortsOptions> shortsOptions) : ICommentProvider
{
    private readonly YouTubeOptions _youTube = youTubeOptions.Value;
    private readonly ShortsOptions _shorts = shortsOptions.Value;

    public string ProviderName => "YouTube";

    public bool IsConfigured =>
        _youTube.Enabled &&
        !string.IsNullOrWhiteSpace(_youTube.ClientId) &&
        !string.IsNullOrWhiteSpace(_youTube.ClientSecret);

    public async Task<IReadOnlyList<ImportedComment>>
        FetchOwnChannelCommentsAsync(
            DateTimeOffset? publishedAfter,
            CancellationToken cancellationToken)
    {
        if (!IsConfigured)
        {
            throw new ProviderException(
                "Configure e conecte o YouTube antes de importar comentários.");
        }

        if (!await tokens.HasScopeAsync(
                YouTubeService.CommentsScope,
                cancellationToken))
        {
            throw new ProviderException(
                "A conexão do YouTube ainda não possui permissão para ler comentários. Reconecte a conta e autorize o acesso aos comentários.");
        }

        var accessToken = await tokens.GetAccessTokenAsync(cancellationToken);
        var channelId = await GetOwnChannelIdAsync(
            accessToken,
            cancellationToken);
        var comments = new List<ImportedComment>();
        string? pageToken = null;
        var maximumPages = Math.Max(1, _shorts.MaxCommentPagesPerImport);

        for (var page = 0; page < maximumPages; page++)
        {
            var url =
                "https://www.googleapis.com/youtube/v3/commentThreads" +
                "?part=snippet&textFormat=plainText&maxResults=100" +
                $"&allThreadsRelatedToChannelId={Uri.EscapeDataString(channelId)}";
            if (!string.IsNullOrWhiteSpace(pageToken))
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw await CreateCommentsApiErrorAsync(
                    response,
                    cancellationToken);
            }

            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            foreach (var item in document.RootElement
                         .GetProperty("items")
                         .EnumerateArray())
            {
                var thread = item.GetProperty("snippet");
                var top = thread.GetProperty("topLevelComment");
                var snippet = top.GetProperty("snippet");
                var publishedAt = snippet.GetProperty("publishedAt")
                    .GetDateTimeOffset();
                if (publishedAfter.HasValue &&
                    publishedAt <= publishedAfter.Value)
                {
                    continue;
                }

                var commentId = top.GetProperty("id").GetString() ?? "";
                var videoId = snippet.TryGetProperty("videoId", out var video)
                    ? video.GetString() ?? ""
                    : "";
                comments.Add(new ImportedComment(
                    ProviderName,
                    commentId,
                    videoId,
                    snippet.TryGetProperty("authorDisplayName", out var author)
                        ? author.GetString() ?? "Usuário do YouTube"
                        : "Usuário do YouTube",
                    snippet.GetProperty("textDisplay").GetString() ?? "",
                    publishedAt,
                    snippet.TryGetProperty("likeCount", out var likes)
                        ? likes.GetInt32()
                        : 0,
                    thread.TryGetProperty("totalReplyCount", out var replies)
                        ? replies.GetInt32()
                        : 0,
                    $"https://www.youtube.com/watch?v={videoId}&lc={commentId}"));
            }

            pageToken = document.RootElement.TryGetProperty(
                "nextPageToken",
                out var next)
                ? next.GetString()
                : null;
            if (string.IsNullOrWhiteSpace(pageToken))
            {
                break;
            }
        }

        return comments;
    }

    private static async Task<ProviderException> CreateCommentsApiErrorAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        string? reason = null;
        try
        {
            await using var stream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            reason = document.RootElement
                .GetProperty("error")
                .GetProperty("errors")[0]
                .GetProperty("reason")
                .GetString();
        }
        catch (JsonException)
        {
            // A resposta sem o envelope padrão ainda recebe uma mensagem útil.
        }
        catch (InvalidOperationException)
        {
            // A resposta sem o envelope padrão ainda recebe uma mensagem útil.
        }
        catch (KeyNotFoundException)
        {
            // A resposta sem o envelope padrão ainda recebe uma mensagem útil.
        }

        var message = reason switch
        {
            "insufficientPermissions" =>
                "A autorização do YouTube não permite ler comentários. Reconecte a conta e autorize o acesso aos comentários.",
            "quotaExceeded" or "dailyLimitExceeded" =>
                "A quota da API do YouTube foi atingida. Aguarde a renovação da quota ou revise os limites no Google Cloud.",
            "commentsDisabled" =>
                "Os comentários estão desativados no vídeo consultado.",
            "channelNotFound" =>
                "O canal conectado não foi encontrado pelo YouTube.",
            "forbidden" =>
                "O YouTube recusou o acesso aos comentários. Confirme que a conta conectada é proprietária do canal.",
            _ =>
                "O YouTube não permitiu importar os comentários."
        };
        return new ProviderException(
            message,
            isTransient: (int)response.StatusCode >= 500);
    }

    private async Task<string> GetOwnChannelIdAsync(
        string accessToken,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            "https://www.googleapis.com/youtube/v3/channels" +
            "?part=id&mine=true&maxResults=1");
        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await httpClient.SendAsync(
            request,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ProviderException(
                "Não foi possível identificar o canal conectado ao YouTube.",
                isTransient: (int)response.StatusCode >= 500);
        }

        await using var stream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var items = document.RootElement.GetProperty("items");
        if (items.GetArrayLength() == 0)
        {
            throw new ProviderException(
                "A conta conectada não possui um canal do YouTube.");
        }

        return items[0].GetProperty("id").GetString()
            ?? throw new ProviderException(
                "O YouTube não retornou o identificador do canal.");
    }
}

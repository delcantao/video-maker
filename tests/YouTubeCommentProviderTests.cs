using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class YouTubeCommentProviderTests
{
    [Fact]
    public async Task RequiresCommentsScopeBeforeCallingApi()
    {
        var tokens = new StubTokens(hasScope: false);
        var handler = new CommentsHandler("forbidden");
        var provider = CreateProvider(tokens, handler);

        var exception = await Assert.ThrowsAsync<ProviderException>(
            () => provider.FetchOwnChannelCommentsAsync(
                null,
                CancellationToken.None));

        Assert.Contains(
            "autorize o acesso aos comentários",
            exception.UserMessage,
            StringComparison.OrdinalIgnoreCase);
        Assert.Equal(YouTubeService.CommentsScope, tokens.RequestedScope);
        Assert.Equal(0, handler.RequestCount);
    }

    [Theory]
    [InlineData(
        "insufficientPermissions",
        "Reconecte a conta")]
    [InlineData(
        "quotaExceeded",
        "quota da API do YouTube")]
    [InlineData(
        "commentsDisabled",
        "comentários estão desativados")]
    [InlineData(
        "forbidden",
        "proprietária do canal")]
    public async Task ReportsActualYouTubeErrorReason(
        string reason,
        string expectedMessage)
    {
        var provider = CreateProvider(
            new StubTokens(hasScope: true),
            new CommentsHandler(reason));

        var exception = await Assert.ThrowsAsync<ProviderException>(
            () => provider.FetchOwnChannelCommentsAsync(
                null,
                CancellationToken.None));

        Assert.Contains(
            expectedMessage,
            exception.UserMessage,
            StringComparison.OrdinalIgnoreCase);
    }

    private static YouTubeCommentProvider CreateProvider(
        IYouTubeAccessTokenProvider tokens,
        HttpMessageHandler handler) =>
        new(
            new HttpClient(handler),
            tokens,
            Options.Create(new YouTubeOptions
            {
                Enabled = true,
                ClientId = "client-id",
                ClientSecret = "client-secret"
            }),
            Options.Create(new ShortsOptions
            {
                MaxCommentPagesPerImport = 1
            }));

    private sealed class StubTokens(bool hasScope)
        : IYouTubeAccessTokenProvider
    {
        public string? RequestedScope { get; private set; }

        public Task<string> GetAccessTokenAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult("access-token");

        public Task<bool> HasScopeAsync(
            string scope,
            CancellationToken cancellationToken)
        {
            RequestedScope = scope;
            return Task.FromResult(hasScope);
        }
    }

    private sealed class CommentsHandler(string reason) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            var uri = request.RequestUri?.ToString() ?? "";
            if (uri.Contains("/youtube/v3/channels?", StringComparison.Ordinal))
            {
                return Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new
                        {
                            items = new[]
                            {
                                new { id = "UC-test-channel" }
                            }
                        })
                    });
            }

            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = JsonContent.Create(new
                    {
                        error = new
                        {
                            errors = new[]
                            {
                                new
                                {
                                    reason,
                                    message = "YouTube API error."
                                }
                            },
                            code = 403,
                            message = "YouTube API error."
                        }
                    })
                });
        }
    }
}

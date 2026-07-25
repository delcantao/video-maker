using System.Net;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

internal static class HttpRetry
{
    public static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        Func<HttpRequestMessage> requestFactory,
        int maxAttempts,
        CancellationToken cancellationToken)
    {
        maxAttempts = Math.Max(1, maxAttempts);
        Exception? lastException = null;

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            TimeSpan? retryDelay = null;
            try
            {
                using var request = requestFactory();
                var response = await client.SendAsync(
                    request,
                    HttpCompletionOption.ResponseHeadersRead,
                    cancellationToken);
                if (!IsTransient(response.StatusCode) || attempt == maxAttempts)
                {
                    return response;
                }

                retryDelay = GetRetryDelay(response, attempt);
                response.Dispose();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (
                exception is HttpRequestException or TaskCanceledException)
            {
                lastException = exception;
                if (attempt == maxAttempts)
                {
                    break;
                }
            }

            await Task.Delay(
                retryDelay ?? TimeSpan.FromSeconds(attempt),
                cancellationToken);
        }

        throw new ProviderException(
            "O provedor não respondeu após novas tentativas.",
            isTransient: true,
            lastException);
    }

    public static bool IsTransient(HttpStatusCode statusCode) =>
        statusCode == HttpStatusCode.TooManyRequests ||
        (int)statusCode >= 500;

    private static TimeSpan GetRetryDelay(
        HttpResponseMessage response,
        int attempt)
    {
        var retryAfter = response.Headers.RetryAfter;
        var delay = retryAfter?.Delta;
        if (delay is null && retryAfter?.Date is not null)
        {
            delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
        }

        if (delay is null || delay.Value <= TimeSpan.Zero)
        {
            delay = TimeSpan.FromSeconds(attempt);
        }

        return delay.Value > TimeSpan.FromMinutes(1)
            ? TimeSpan.FromMinutes(1)
            : delay.Value;
    }
}

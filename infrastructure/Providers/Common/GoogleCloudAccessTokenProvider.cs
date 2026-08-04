using Google.Apis.Auth.OAuth2;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure;

public interface IGoogleCloudAccessTokenProvider
{
    Task<string> GetAccessTokenAsync(CancellationToken cancellationToken);
}

public sealed class GoogleCloudAccessTokenProvider :
    IGoogleCloudAccessTokenProvider
{
    private const string CloudPlatformScope =
        "https://www.googleapis.com/auth/cloud-platform";

    public async Task<string> GetAccessTokenAsync(
        CancellationToken cancellationToken)
    {
        try
        {
            var credential = await GoogleCredential
                .GetApplicationDefaultAsync(cancellationToken);
            if (credential.IsCreateScopedRequired)
            {
                credential = credential.CreateScoped(CloudPlatformScope);
            }

            return await credential.UnderlyingCredential
                .GetAccessTokenForRequestAsync(
                    cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ProviderException(
                "Não foi possível autenticar no Google Cloud. " +
                "Configure Application Default Credentials.",
                innerException: exception);
        }
    }
}

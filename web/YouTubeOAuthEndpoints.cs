using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web;

public static class YouTubeOAuthEndpoints
{
    private const string NonceCookieName = "videomaker.youtube.oauth.nonce";
    private const string ProtectorPurpose = "VideoMaker.YouTube.OAuthState.v1";

    public static IEndpointRouteBuilder MapYouTubeOAuth(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
            "/youtube/oauth/connect",
            StartAuthorizationAsync);
        endpoints.MapGet(
            "/youtube/oauth/callback",
            CompleteAuthorizationAsync)
            .AllowAnonymous();
        return endpoints;
    }

    private static IResult StartAuthorizationAsync(
        Guid? projectId,
        HttpContext context,
        IYouTubeService youTube,
        IDataProtectionProvider dataProtectionProvider)
    {
        if (!youTube.IsConfigured)
        {
            return Results.Problem(
                "Configure YouTube:ClientId, YouTube:ClientSecret e YouTube:RedirectUri.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        var nonce = WebEncoders.Base64UrlEncode(
            RandomNumberGenerator.GetBytes(32));
        context.Response.Cookies.Append(
            NonceCookieName,
            nonce,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = context.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10),
                IsEssential = true
            });
        var payload = JsonSerializer.Serialize(
            new OAuthState(projectId, nonce));
        var protector = dataProtectionProvider
            .CreateProtector(ProtectorPurpose)
            .ToTimeLimitedDataProtector();
        var protectedState = protector.Protect(
            Encoding.UTF8.GetBytes(payload),
            DateTimeOffset.UtcNow.AddMinutes(10));
        var state = WebEncoders.Base64UrlEncode(protectedState);
        return Results.Redirect(youTube.CreateAuthorizationUrl(state));
    }

    private static async Task<IResult> CompleteAuthorizationAsync(
        string? code,
        string? state,
        string? error,
        HttpContext context,
        IYouTubeService youTube,
        IDataProtectionProvider dataProtectionProvider,
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(error))
        {
            return Results.Problem(
                "A autorização do YouTube foi cancelada ou recusada.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (string.IsNullOrWhiteSpace(code) ||
            string.IsNullOrWhiteSpace(state))
        {
            return Results.BadRequest(
                "O retorno OAuth do YouTube está incompleto.");
        }

        OAuthState oauthState;
        try
        {
            var protector = dataProtectionProvider
                .CreateProtector(ProtectorPurpose)
                .ToTimeLimitedDataProtector();
            var payload = protector.Unprotect(
                WebEncoders.Base64UrlDecode(state),
                out _);
            oauthState = JsonSerializer.Deserialize<OAuthState>(
                Encoding.UTF8.GetString(payload))
                ?? throw new CryptographicException();
        }
        catch (Exception exception) when (
            exception is CryptographicException or
                FormatException or
                JsonException)
        {
            return Results.BadRequest(
                "O estado da autorização do YouTube expirou ou é inválido.");
        }

        if (!context.Request.Cookies.TryGetValue(
                NonceCookieName,
                out var cookieNonce) ||
            !FixedTimeEquals(cookieNonce, oauthState.Nonce))
        {
            return Results.BadRequest(
                "Não foi possível validar a origem da autorização do YouTube.");
        }

        context.Response.Cookies.Delete(NonceCookieName);
        try
        {
            await youTube.CompleteAuthorizationAsync(
                code,
                cancellationToken);
        }
        catch (ProviderException exception)
        {
            return Results.Problem(
                exception.UserMessage,
                statusCode: StatusCodes.Status400BadRequest);
        }

        var projectExists =
            oauthState.ProjectId is not null &&
            await db.Projects
                .AsNoTracking()
                .AnyAsync(
                    project => project.Id == oauthState.ProjectId,
                    cancellationToken);
        return Results.Redirect(
            projectExists
                ? $"/app/projects/{oauthState.ProjectId}"
                : "/app/projects");
    }

    private static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(
                   leftBytes,
                   rightBytes);
    }

    private sealed record OAuthState(Guid? ProjectId, string Nonce);
}

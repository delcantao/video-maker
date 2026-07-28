namespace VideoMaker.Web.Security;

public sealed class SecurityHeadersMiddleware(RequestDelegate next)
{
    private static readonly PathString[] PrivatePrefixes =
    [
        "/app",
        "/projects",
        "/scene",
        "/api",
        "/youtube",
        "/login"
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers.XContentTypeOptions = "nosniff";
        headers.XFrameOptions = "DENY";
        headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
        headers.ContentSecurityPolicy =
            "default-src 'self'; " +
            "script-src 'self' 'unsafe-inline' 'unsafe-eval' https://cdn.jsdelivr.net; " +
            "style-src 'self' 'unsafe-inline'; " +
            "img-src 'self' data: https:; " +
            "media-src 'self' blob:; " +
            "connect-src 'self'; " +
            "font-src 'self' data:; " +
            "frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        headers.Append(
            "Permissions-Policy",
            "camera=(), microphone=(), geolocation=(), payment=()");
        if (context.Request.IsHttps)
        {
            headers.StrictTransportSecurity =
                "max-age=31536000; includeSubDomains";
        }

        if (PrivatePrefixes.Any(prefix =>
                context.Request.Path.StartsWithSegments(prefix)))
        {
            headers["X-Robots-Tag"] = "noindex, nofollow, noarchive";
        }

        await next(context);
    }
}

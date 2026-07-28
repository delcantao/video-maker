using System.Text;
using Microsoft.Extensions.Options;
using VideoMaker.Web.Configuration;

namespace VideoMaker.Web;

public static class PublicEndpoints
{
    private static readonly string[] PublicPaths =
    [
        "/",
        "/privacidade",
        "/termos",
        "/suporte"
    ];

    public static IEndpointRouteBuilder MapPublicEndpoints(
        this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(
                "/robots.txt",
                (IOptions<PublicSiteOptions> configured) =>
                {
                    var options = configured.Value;
                    var body =
                        $"""
                        User-agent: *
                        Allow: /
                        Disallow: /login
                        Disallow: /app
                        Disallow: /projects
                        Disallow: /scene
                        Disallow: /api
                        Disallow: /youtube

                        Sitemap: {options.GetCanonicalUrl("/sitemap.xml")}
                        """;
                    return Results.Text(body, "text/plain", Encoding.UTF8);
                })
            .AllowAnonymous();

        endpoints.MapGet(
                "/sitemap.xml",
                (IOptions<PublicSiteOptions> configured) =>
                {
                    var options = configured.Value;
                    var entries = string.Join(
                        Environment.NewLine,
                        PublicPaths.Select(path =>
                            $"  <url><loc>{System.Net.WebUtility.HtmlEncode(options.GetCanonicalUrl(path))}</loc></url>"));
                    var body =
                        $"""
                        <?xml version="1.0" encoding="UTF-8"?>
                        <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
                        {entries}
                        </urlset>
                        """;
                    return Results.Text(
                        body,
                        "application/xml",
                        Encoding.UTF8);
                })
            .AllowAnonymous();

        return endpoints;
    }
}

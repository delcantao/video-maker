namespace VideoMaker.Web.Configuration;

public sealed class PublicSiteOptions
{
    public const string SectionName = "PublicSite";

    public string ProjectName { get; set; } = "AI Video Factory";
    public string PublicDomain { get; set; } = "http://localhost:8080";
    public string ResponsibleName { get; set; } = "Responsável pela aplicação";
    public string SupportEmail { get; set; } = "suporte@example.com";
    public string PostalAddress { get; set; } =
        "PREENCHER: endereço do responsável";
    public string YouTubeTermsUrl { get; set; } =
        "https://www.youtube.com/t/terms";
    public string GooglePrivacyUrl { get; set; } =
        "https://policies.google.com/privacy";
    public string GooglePermissionsUrl { get; set; } =
        "https://myaccount.google.com/permissions";

    public string GetCanonicalUrl(string path)
    {
        var domain = PublicDomain.Trim().TrimEnd('/');
        var normalizedPath = path.StartsWith('/') ? path : $"/{path}";
        return $"{domain}{normalizedPath}";
    }
}

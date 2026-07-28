namespace VideoMaker.Web.Security;

public sealed class AdminAuthOptions
{
    public const string SectionName = "AdminAuth";

    public string Username { get; set; } = "admin";
    public string PasswordHash { get; set; } = "";
    public bool RequireSecureCookie { get; set; } = true;
    public int SessionHours { get; set; } = 8;
}

using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using VideoMaker.Web.Security;

namespace VideoMaker.Web.Pages;

[EnableRateLimiting("login")]
public sealed class LoginModel(
    AdminCredentialValidator credentials,
    IOptions<AdminAuthOptions> configured) : PageModel
{
    private const string GenericError =
        "Não foi possível entrar com as credenciais informadas.";

    [BindProperty]
    [Required(ErrorMessage = "Informe o usuário.")]
    public string Username { get; set; } = "";

    [BindProperty]
    [Required(ErrorMessage = "Informe a senha.")]
    [DataType(DataType.Password)]
    public string Password { get; set; } = "";

    [BindProperty]
    public bool RememberMe { get; set; }

    public string ReturnUrl { get; private set; } = "/app";

    public IActionResult OnGet(string? returnUrl)
    {
        ReturnUrl = GetSafeReturnUrl(returnUrl);
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(ReturnUrl);
        }

        return Page();
    }

    public async Task<IActionResult> OnPostAsync(
        string? returnUrl,
        CancellationToken cancellationToken)
    {
        ReturnUrl = GetSafeReturnUrl(returnUrl);
        if (!ModelState.IsValid ||
            !credentials.Validate(Username, Password))
        {
            ModelState.AddModelError(string.Empty, GenericError);
            Password = "";
            return Page();
        }

        var options = configured.Value;
        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.Name, options.Username),
                new Claim(ClaimTypes.Role, "Administrator")
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);
        var authentication = new AuthenticationProperties
        {
            IsPersistent = RememberMe,
            AllowRefresh = true
        };
        if (RememberMe)
        {
            authentication.ExpiresUtc = DateTimeOffset.UtcNow.AddHours(
                Math.Clamp(options.SessionHours, 1, 24));
        }

        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            new ClaimsPrincipal(identity),
            authentication);
        return LocalRedirect(ReturnUrl);
    }

    private string GetSafeReturnUrl(string? returnUrl) =>
        !string.IsNullOrWhiteSpace(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? returnUrl
            : "/app";
}

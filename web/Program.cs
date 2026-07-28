using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using System.Text.Json.Serialization;
using DotNetEnv;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Realtime;
using VideoMaker.Web;
using VideoMaker.Web.Configuration;
using VideoMaker.Web.Security;
#if DEBUG
Env.Load("D:/repos/_IA/VideoMaker/.env");
#endif
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddProblemDetails();
builder.Services.Configure<PublicSiteOptions>(
    builder.Configuration.GetSection(PublicSiteOptions.SectionName));
builder.Services.Configure<AdminAuthOptions>(
    builder.Configuration.GetSection(AdminAuthOptions.SectionName));
var adminAuth = builder.Configuration
    .GetSection(AdminAuthOptions.SectionName)
    .Get<AdminAuthOptions>() ?? new AdminAuthOptions();
builder.Services
    .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = adminAuth.RequireSecureCookie
            ? "__Host-VideoMaker.Admin"
            : "VideoMaker.Admin";
        options.Cookie.HttpOnly = true;
        options.Cookie.IsEssential = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = adminAuth.RequireSecureCookie
            ? CookieSecurePolicy.Always
            : CookieSecurePolicy.SameAsRequest;
        options.LoginPath = "/login";
        options.AccessDeniedPath = "/login";
        options.ExpireTimeSpan = TimeSpan.FromHours(
            Math.Clamp(adminAuth.SessionHours, 1, 24));
        options.SlidingExpiration = true;
    });
builder.Services.AddAuthorization(options =>
{
    options.FallbackPolicy = new AuthorizationPolicyBuilder()
        .RequireAuthenticatedUser()
        .Build();
});
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.Name = adminAuth.RequireSecureCookie
        ? "__Host-VideoMaker.Antiforgery"
        : "VideoMaker.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.IsEssential = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = adminAuth.RequireSecureCookie
        ? CookieSecurePolicy.Always
        : CookieSecurePolicy.SameAsRequest;
    options.HeaderName = "X-CSRF-TOKEN";
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, cancellationToken) =>
    {
        context.HttpContext.Response.ContentType =
            "text/plain; charset=utf-8";
        await context.HttpContext.Response.WriteAsync(
            "Muitas tentativas de acesso. Aguarde um minuto e tente novamente.",
            cancellationToken);
    };
    options.AddPolicy(
        "login",
        context =>
        {
            var client = context.Connection.RemoteIpAddress?.ToString()
                ?? "unknown";
            return HttpMethods.IsPost(context.Request.Method)
                ? RateLimitPartition.GetFixedWindowLimiter(
                    client,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    })
                : RateLimitPartition.GetNoLimiter(client);
        });
});
builder.Services.AddSingleton<AdminCredentialValidator>();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddVideoMakerInfrastructure(builder.Configuration);
builder.Services.AddSingleton<ProjectChangeHub>();
builder.Services.AddHostedService<PostgresProjectChangeListener>();

var app = builder.Build();

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders =
        ForwardedHeaders.XForwardedFor |
        ForwardedHeaders.XForwardedProto
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseStaticFiles();

var storage = app.Services.GetRequiredService<IOptions<AssetStorageOptions>>().Value;
var mediaRoot = Path.GetFullPath(storage.RootPath);
Directory.CreateDirectory(mediaRoot);
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/media") &&
        context.User.Identity?.IsAuthenticated != true)
    {
        await context.ChallengeAsync();
        return;
    }

    await next();
});
app.UseAuthorization();
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRoot),
    RequestPath = "/media"
});
app.Use(async (context, next) =>
{
    if (HttpMethods.IsPost(context.Request.Method) ||
        HttpMethods.IsPut(context.Request.Method) ||
        HttpMethods.IsPatch(context.Request.Method) ||
        HttpMethods.IsDelete(context.Request.Method))
    {
        try
        {
            var antiforgery = context.RequestServices
                .GetRequiredService<IAntiforgery>();
            await antiforgery.ValidateRequestAsync(context);
        }
        catch (AntiforgeryValidationException)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            await context.Response.WriteAsync(
                "A solicitação expirou ou não pôde ser validada. Atualize a página e tente novamente.");
            return;
        }
    }

    await next();
});
app.MapRazorPages();
app.MapVideoMakerApi();
app.MapProjectEventStream();
app.MapPublicEndpoints();

await EnsureDatabaseAsync(app.Services, app.Lifetime.ApplicationStopping);
await app.RunAsync();

static async Task EnsureDatabaseAsync(
    IServiceProvider services,
    CancellationToken cancellationToken)
{
    for (var attempt = 1; attempt <= 10; attempt++)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<VideoMakerDbContext>();
            await db.Database.MigrateAsync(cancellationToken);
            return;
        }
        catch when (attempt < 10 && !cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
        }
    }
}

public partial class Program;

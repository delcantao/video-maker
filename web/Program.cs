using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using System.Text.Json.Serialization;
using DotNetEnv;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Web;
#if DEBUG
Env.Load("D:/repos/_IA/VideoMaker/.env");
#endif
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorPages();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddVideoMakerInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseStaticFiles();

var storage = app.Services.GetRequiredService<IOptions<AssetStorageOptions>>().Value;
var mediaRoot = Path.GetFullPath(storage.RootPath);
Directory.CreateDirectory(mediaRoot);
app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRoot),
    RequestPath = "/media"
});

app.UseRouting();
app.MapRazorPages();
app.MapVideoMakerApi();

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

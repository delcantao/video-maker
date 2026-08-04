using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;

namespace VideoMaker.Web;

public static class ApiEndpoints
{
    private static readonly JsonSerializerOptions RequestJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };
    private static readonly JsonSerializerOptions SourceJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static IEndpointRouteBuilder MapVideoMakerApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/projects", CreateProjectAsync);
        endpoints.MapGet("/projects", GetProjectsAsync);
        endpoints.MapGet("/projects/{id:guid}", GetProjectAsync);
        endpoints.MapGet("/api/videos/{id:guid}/costs", GetVideoCostsAsync);

        endpoints.MapPost("/projects/{id:guid}/generate-script",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateScript, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-scenes",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateScenes, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-audio",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateAudio, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-assets",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateAssets, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-draft",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateDraft, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-thumbnail",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.GenerateThumbnail, db, token));
        endpoints.MapPost("/projects/{id:guid}/generate-instagram-thumbnail",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(
                    id,
                    JobType.GenerateInstagramThumbnail,
                    db,
                    token));
        endpoints.MapPost("/projects/{id:guid}/render",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueProjectJobAsync(id, JobType.Render, db, token));
        endpoints.MapPost(
            "/projects/{id:guid}/render-options",
            UpdateRenderOptionsAsync);
        endpoints.MapPost(
            "/projects/{id:guid}/upload-youtube",
            QueueYouTubeUploadAsync);
        endpoints.MapPost(
            "/projects/{id:guid}/delete",
            DeleteProjectAsync);
        endpoints.MapDelete(
            "/projects/{id:guid}",
            DeleteProjectAsync);

        endpoints.MapPost("/scene/{id:guid}/regenerate",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueSceneJobAsync(id, JobType.RegenerateSceneVisual, db, token));
        endpoints.MapPost("/scene/{id:guid}/regenerate-audio",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueSceneJobAsync(id, JobType.RegenerateSceneAudio, db, token));
        endpoints.MapPost("/scene/{id:guid}/regenerate-video",
            (Guid id, VideoMakerDbContext db, CancellationToken token) =>
                QueueSceneJobAsync(id, JobType.RegenerateSceneVisual, db, token));
        endpoints.MapPut("/scene/{id:guid}", UpdateSceneAsync);
        endpoints.MapYouTubeOAuth();
        return endpoints;
    }

    private static async Task<IResult> GetVideoCostsAsync(
        Guid id,
        VideoMakerDbContext db,
        IVideoApiUsageTracker usageTracker,
        CancellationToken cancellationToken)
    {
        if (!await db.Projects
                .AsNoTracking()
                .AnyAsync(project => project.Id == id, cancellationToken))
        {
            return Results.NotFound();
        }

        var summary = await usageTracker.GetVideoSummaryAsync(
            id,
            cancellationToken);
        return Results.Ok(summary);
    }

    private static async Task<IResult> CreateProjectAsync(
        HttpRequest request,
        HttpResponse response,
        VideoMakerDbContext db,
        ICharacterService characters,
        IOptions<LongFormGenerationOptions> longFormGenerationOptions,
        CancellationToken cancellationToken)
    {
        var input = await ReadCreateRequestAsync(request, cancellationToken);
        if (input is null || string.IsNullOrWhiteSpace(input.Question))
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["question"] = ["Informe pelo menos uma pergunta."]
            });
        }

        var question = input.Question.Trim();
        if (question.Length > 8_000)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["question"] = ["A pergunta deve ter no máximo 8.000 caracteres."]
            });
        }

        var kind = ParseCreateProjectKind(input.Kind);
        var longFormOptions = longFormGenerationOptions.Value;
        if (kind == ProjectKind.LongForm && !longFormOptions.Enabled)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["kind"] = ["A geração de vídeos longos está desativada."]
            });
        }

        var project = new VideoProject
        {
            Title = string.IsNullOrWhiteSpace(input.Title)
                ? CreateTitle(question)
                : input.Title.Trim()[..Math.Min(input.Title.Trim().Length, 160)],
            OriginalQuestion = question,
            CharacterId = input.CharacterId,
            BurnSubtitles = input.BurnSubtitles,
            Kind = kind,
            AspectRatio = kind == ProjectKind.LongForm ? "16:9" : null,
            TextModel = kind == ProjectKind.LongForm
                ? longFormOptions.TextModel
                : null,
            MinSceneDurationSeconds = kind == ProjectKind.LongForm
                ? longFormOptions.MinSceneDurationSeconds
                : null,
            MaxSceneDurationSeconds = kind == ProjectKind.LongForm
                ? longFormOptions.MaxSceneDurationSeconds
                : null,
            Status = ProjectStatus.Generating,
            ProgressPercent = 2
        };
        await characters.EnsureProjectCharacterAsync(
            project,
            cancellationToken);
        project.Jobs.Add(new ProjectJob
        {
            ProjectId = project.Id,
            Type = JobType.GenerateDraft
        });

        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);

        var appUrl = $"/app/projects/{project.Id}";
        if (request.Headers.ContainsKey("HX-Request"))
        {
            response.Headers.Append("HX-Redirect", appUrl);
            return Results.NoContent();
        }

        if (request.HasFormContentType)
        {
            return Results.Redirect(appUrl);
        }

        return Results.Created($"/projects/{project.Id}", new
        {
            project.Id,
            project.Title,
            project.OriginalQuestion,
            project.CharacterId,
            project.CharacterName,
            Kind = project.Kind.ToString(),
            Status = project.Status.ToString(),
            project.ProgressPercent,
            project.CreatedAt
        });
    }

    private static async Task<IResult> GetProjectsAsync(
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        var projects = await db.Projects
            .AsNoTracking()
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new
            {
                x.Id,
                x.Title,
                x.OriginalQuestion,
                Kind = x.Kind.ToString(),
                Status = x.Status.ToString(),
                x.ProgressPercent,
                SceneCount = x.Scenes.Count,
                x.CreatedAt,
                x.UpdatedAt
            })
            .ToListAsync(cancellationToken);
        return Results.Ok(projects);
    }

    private static async Task<IResult> GetProjectAsync(
        Guid id,
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects
            .AsNoTracking()
            .AsSplitQuery()
            .Include(x => x.Script)
            .Include(x => x.Scenes.OrderBy(scene => scene.Order))
                .ThenInclude(x => x.Assets)
            .Include(x => x.Jobs.OrderByDescending(job => job.CreatedAt).Take(10))
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (project is null)
        {
            return Results.NotFound();
        }

        return Results.Ok(new
        {
            project.Id,
            project.Title,
            project.OriginalQuestion,
            Kind = project.Kind.ToString(),
            project.DesiredDurationSeconds,
            project.TargetSceneCount,
            project.MinSceneDurationSeconds,
            project.MaxSceneDurationSeconds,
            project.TextModel,
            Status = project.Status.ToString(),
            project.ProgressPercent,
            project.FinalVideoPath,
            project.ThumbnailPath,
            project.ThumbnailBackgroundPath,
            project.ThumbnailQuestion,
            project.ThumbnailProvider,
            project.ThumbnailModel,
            project.InstagramThumbnailPath,
            project.InstagramThumbnailBackgroundPath,
            project.InstagramThumbnailQuestion,
            project.InstagramThumbnailProvider,
            project.InstagramThumbnailModel,
            project.YouTubeVideoId,
            project.YouTubeUrl,
            project.YouTubeUploadedAt,
            project.YouTubeThumbnailUploaded,
            project.YouTubeUploadWarning,
            project.LastError,
            Script = project.Script?.FullText,
            ScriptDetails = project.Script is null
                ? null
                : new
                {
                    project.Script.Title,
                    project.Script.Hook,
                    project.Script.FullText,
                    project.Script.Conclusion,
                    project.Script.Provider,
                    project.Script.Model
                },
            project.CreatedAt,
            project.UpdatedAt,
            Scenes = project.Scenes.Select(scene => new
            {
                scene.Id,
                scene.Order,
                scene.Narration,
                scene.DurationSeconds,
                VisualType = scene.VisualType.ToString(),
                scene.Prompt,
                scene.Caption,
                Status = scene.Status.ToString(),
                scene.AudioDurationSeconds,
                scene.VideoDurationSeconds,
                scene.ExternalJobId,
                scene.ErrorMessage,
                scene.AttemptCount,
                scene.StartedAt,
                scene.CompletedAt,
                Assets = scene.Assets.Select(asset => new
                {
                    asset.Id,
                    Type = asset.Type.ToString(),
                    asset.FilePath,
                    asset.Provider,
                    asset.Model,
                    asset.ExternalJobId,
                    asset.DurationSeconds,
                    Source = ReadStockMediaAttribution(asset.SourceMetadataJson),
                    asset.CreatedAt
                })
            }),
            Jobs = project.Jobs.Select(job => new
            {
                job.Id,
                Type = job.Type.ToString(),
                Status = job.Status.ToString(),
                job.Error,
                job.CreatedAt,
                job.StartedAt,
                job.CompletedAt
            })
        });
    }

    private static async Task<IResult> QueueProjectJobAsync(
        Guid projectId,
        JobType type,
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(
            x => x.Id == projectId,
            cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        if (type == JobType.Render)
        {
            var scenes = await db.Scenes
                .AsNoTracking()
                .Include(x => x.Assets)
                .Where(x => x.ProjectId == projectId)
                .ToListAsync(cancellationToken);
            var issue = RenderReadiness.FindIssue(
                scenes,
                project.BurnSubtitles);
            if (issue is not null)
            {
                return Results.Conflict(new { error = issue });
            }
        }

        var existing = await db.Jobs
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.ProjectId == projectId &&
                     x.Type == type &&
                     (x.Status == JobStatus.Pending || x.Status == JobStatus.Running),
                cancellationToken);
        if (existing is not null)
        {
            return Results.Accepted(value: new { existing.Id, Status = existing.Status.ToString() });
        }

        var job = new ProjectJob { ProjectId = projectId, Type = type };
        db.Jobs.Add(job);
        project.Status = type switch
        {
            JobType.Render => ProjectStatus.Rendering,
            JobType.UploadYouTube => ProjectStatus.Publishing,
            _ => ProjectStatus.Generating
        };
        if (type is not JobType.Render and
            not JobType.GenerateThumbnail and
            not JobType.GenerateInstagramThumbnail and
            not JobType.UploadYouTube)
        {
            project.FinalVideoPath = null;
        }

        if (type == JobType.Render)
        {
            project.YouTubeVideoId = null;
            project.YouTubeUrl = null;
            project.YouTubeUploadedAt = null;
            project.YouTubeThumbnailUploaded = false;
            project.YouTubeUploadWarning = null;
        }

        if (type == JobType.UploadYouTube)
        {
            var generatedShort = await db.GeneratedVideos
                .SingleOrDefaultAsync(
                    item => item.ProjectId == projectId,
                    cancellationToken);
            if (generatedShort is not null)
            {
                generatedShort.Status = GeneratedVideoStatus.Publishing;
                generatedShort.Error = null;
                generatedShort.CompletedAt = null;
                generatedShort.UpdatedAt = DateTimeOffset.UtcNow;
            }
        }

        project.LastError = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.Accepted(value: new { job.Id, Status = job.Status.ToString() });
    }

    private static async Task<IResult> UpdateRenderOptionsAsync(
        Guid id,
        HttpRequest request,
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        var input = await ReadRenderOptionsRequestAsync(
            request,
            cancellationToken);
        if (input is null)
        {
            return Results.BadRequest(new
            {
                error = "Informe se as legendas devem aparecer no vídeo."
            });
        }

        var project = await db.Projects.SingleOrDefaultAsync(
            item => item.Id == id,
            cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        project.BurnSubtitles = input.BurnSubtitles;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return request.Headers.ContainsKey("HX-Request")
            ? Results.NoContent()
            : Results.Ok(new { project.Id, project.BurnSubtitles });
    }

    private static async Task<IResult> QueueYouTubeUploadAsync(
        Guid id,
        VideoMakerDbContext db,
        IYouTubeService youTube,
        CancellationToken cancellationToken)
    {
        if (!youTube.IsConfigured)
        {
            return Results.Conflict(new
            {
                error =
                    "Configure o Client ID, Client Secret e Redirect URI do YouTube."
            });
        }

        if (!await youTube.IsConnectedAsync(cancellationToken))
        {
            return Results.Conflict(new
            {
                error = "Conecte uma conta do YouTube antes de publicar."
            });
        }

        if (!await youTube.HasUploadPermissionAsync(cancellationToken))
        {
            return Results.Conflict(new
            {
                error =
                    "A conta conectada não autorizou o envio de vídeos. Reconecte a conta e permita uploads no YouTube."
            });
        }

        var project = await db.Projects
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == id,
                cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        if (string.IsNullOrWhiteSpace(project.FinalVideoPath))
        {
            return Results.Conflict(new
            {
                error = "Renderize o vídeo antes de enviá-lo ao YouTube."
            });
        }

        if (!string.IsNullOrWhiteSpace(project.YouTubeVideoId) &&
            project.YouTubeThumbnailUploaded)
        {
            return Results.Conflict(new
            {
                error = "Este vídeo já foi enviado ao YouTube."
            });
        }

        return await QueueProjectJobAsync(
            id,
            JobType.UploadYouTube,
            db,
            cancellationToken);
    }

    private static async Task<IResult> DeleteProjectAsync(
        Guid id,
        HttpRequest request,
        HttpResponse response,
        VideoMakerDbContext db,
        LocalFileStorage storage,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var project = await db.Projects
            .Include(item => item.Jobs)
            .SingleOrDefaultAsync(
                item => item.Id == id,
                cancellationToken);
        if (project is null)
        {
            return Results.NotFound();
        }

        if (project.Jobs.Any(job => job.Status == JobStatus.Running))
        {
            return Results.Conflict(new
            {
                error =
                    "Aguarde a tarefa em processamento terminar antes de excluir o projeto."
            });
        }

        db.Projects.Remove(project);
        await db.SaveChangesAsync(cancellationToken);
        try
        {
            storage.DeleteProject(id);
        }
        catch (Exception exception)
        {
            loggerFactory
                .CreateLogger("ProjectDeletion")
                .LogWarning(
                    exception,
                    "O projeto {ProjectId} foi removido do banco, mas alguns arquivos não puderam ser apagados.",
                    id);
        }

        if (request.Headers.ContainsKey("HX-Request"))
        {
            response.Headers.Append("HX-Redirect", "/app/projects");
            return Results.NoContent();
        }

        return Results.Redirect("/app/projects");
    }

    private static async Task<IResult> QueueSceneJobAsync(
        Guid id,
        JobType type,
        VideoMakerDbContext db,
        CancellationToken cancellationToken)
    {
        var scene = await db.Scenes.SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (scene is null)
        {
            return Results.NotFound();
        }

        var existing = await db.Jobs
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.SceneId == id &&
                     x.Type == type &&
                     (x.Status == JobStatus.Pending || x.Status == JobStatus.Running),
                cancellationToken);
        if (existing is not null)
        {
            return Results.Accepted(value: new { existing.Id, Status = existing.Status.ToString() });
        }

        scene.Status = type == JobType.RegenerateSceneAudio
            ? SceneStatus.AudioGenerating
            : SceneStatus.VisualGenerating;
        var project = await db.Projects.SingleAsync(
            x => x.Id == scene.ProjectId,
            cancellationToken);
        project.Status = ProjectStatus.Generating;
        project.FinalVideoPath = null;
        project.LastError = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        db.Jobs.Add(new ProjectJob
        {
            ProjectId = scene.ProjectId,
            SceneId = scene.Id,
            Type = type
        });
        await db.SaveChangesAsync(cancellationToken);
        return Results.Accepted();
    }

    private static async Task<IResult> UpdateSceneAsync(
        Guid id,
        HttpRequest request,
        VideoMakerDbContext db,
        LocalFileStorage storage,
        CancellationToken cancellationToken)
    {
        var scene = await db.Scenes
            .Include(x => x.Assets)
            .SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (scene is null)
        {
            return Results.NotFound();
        }

        var input = await ReadSceneRequestAsync(request, cancellationToken);
        if (input is null)
        {
            return Results.BadRequest();
        }

        var narrationChanged =
            !string.IsNullOrWhiteSpace(input.Narration) &&
            !scene.Narration.Equals(input.Narration.Trim(), StringComparison.Ordinal);
        var promptChanged =
            !string.IsNullOrWhiteSpace(input.Prompt) &&
            !scene.Prompt.Equals(input.Prompt.Trim(), StringComparison.Ordinal);
        var durationChanged =
            input.DurationSeconds is not null &&
            Math.Abs(scene.DurationSeconds - input.DurationSeconds.Value) > 0.01;
        var visualTypeChanged =
            input.VisualType is not null &&
            scene.VisualType != input.VisualType.Value;

        if (narrationChanged)
        {
            scene.Narration = input.Narration!.Trim();
        }

        if (promptChanged)
        {
            scene.Prompt = input.Prompt!.Trim();
        }

        if (durationChanged)
        {
            scene.DurationSeconds = Math.Clamp(input.DurationSeconds!.Value, 1, 60);
        }

        if (visualTypeChanged)
        {
            scene.VisualType = input.VisualType!.Value;
        }

        var invalidAssets = new List<Asset>();
        if (narrationChanged || durationChanged)
        {
            invalidAssets.AddRange(scene.Assets.Where(
                x => x.Type is AssetType.Audio or AssetType.Subtitle));
            storage.Delete(scene.AlignmentFilePath);
            scene.AlignmentFilePath = null;
            scene.AudioDurationSeconds = null;
        }

        if (promptChanged || visualTypeChanged || durationChanged)
        {
            invalidAssets.AddRange(scene.Assets.Where(
                x => x.Type is AssetType.Image or AssetType.Video));
            storage.Delete(storage.GetSceneFile(
                scene.ProjectId,
                scene.Id,
                "source.json"));
            scene.VideoDurationSeconds = null;
            scene.ExternalJobId = null;
        }

        var distinctInvalidAssets = invalidAssets.DistinctBy(x => x.Id).ToArray();
        db.Assets.RemoveRange(distinctInvalidAssets);
        DeleteAssetFiles(distinctInvalidAssets, storage);
        scene.Assets.RemoveAll(x => distinctInvalidAssets.Contains(x));
        scene.Status = RenderReadiness.NeedsDurationReview(scene)
            ? SceneStatus.NeedsReview
            : !scene.Assets.Any(x => x.Type == AssetType.Audio)
                ? SceneStatus.ScriptReady
                : !scene.Assets.Any(
                    x => x.Type is AssetType.Image or AssetType.Video)
                    ? SceneStatus.AudioReady
                    : SceneStatus.VisualReady;
        scene.ErrorMessage = scene.Status == SceneStatus.NeedsReview
            ? RenderReadiness.DurationReviewMessage(scene)
            : null;
        var project = await db.Projects.SingleAsync(x => x.Id == scene.ProjectId, cancellationToken);
        project.Status = ProjectStatus.WaitingApproval;
        project.FinalVideoPath = null;
        project.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
        return Results.NoContent();
    }

    private static async Task<CreateProjectRequest?> ReadCreateRequestAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken);
            var characterId = Guid.TryParse(
                form["characterId"],
                out var parsedCharacterId)
                ? parsedCharacterId
                : (Guid?)null;
            return new CreateProjectRequest(
                form["question"].ToString(),
                form["title"].ToString(),
                characterId,
                ReadFormBoolean(form["burnSubtitles"]),
                form["kind"].ToString());
        }

        return await JsonSerializer.DeserializeAsync<CreateProjectRequest>(
            request.Body,
            RequestJsonOptions,
            cancellationToken);
    }

    private static async Task<UpdateRenderOptionsRequest?>
        ReadRenderOptionsRequestAsync(
            HttpRequest request,
            CancellationToken cancellationToken)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken);
            return new UpdateRenderOptionsRequest(
                ReadFormBoolean(form["burnSubtitles"]));
        }

        return await JsonSerializer.DeserializeAsync<UpdateRenderOptionsRequest>(
            request.Body,
            RequestJsonOptions,
            cancellationToken);
    }

    private static bool ReadFormBoolean(
        Microsoft.Extensions.Primitives.StringValues values) =>
        values.Any(value =>
            value is not null &&
            (value.Equals("true", StringComparison.OrdinalIgnoreCase) ||
             value.Equals("on", StringComparison.OrdinalIgnoreCase) ||
             value == "1"));

    private static async Task<UpdateSceneRequest?> ReadSceneRequestAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            return await JsonSerializer.DeserializeAsync<UpdateSceneRequest>(
                request.Body,
                RequestJsonOptions,
                cancellationToken);
        }

        var form = await request.ReadFormAsync(cancellationToken);
        _ = double.TryParse(
            form["durationSeconds"],
            System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture,
            out var duration);
        _ = Enum.TryParse<VisualType>(form["visualType"], ignoreCase: true, out var visualType);
        return new UpdateSceneRequest(
            form["narration"],
            duration > 0 ? duration : null,
            form["prompt"],
            visualType);
    }

    private static string CreateTitle(string question)
    {
        var firstLine = question
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault() ?? "Novo vídeo";
        firstLine = firstLine.Trim().TrimEnd('?', '.', '!');
        return firstLine.Length <= 80 ? firstLine : firstLine[..77].TrimEnd() + "…";
    }

    private static ProjectKind ParseCreateProjectKind(string? value) =>
        Enum.TryParse<ProjectKind>(value, ignoreCase: true, out var kind) &&
        kind is ProjectKind.Standard or ProjectKind.LongForm
            ? kind
            : ProjectKind.Standard;

    private static StockMediaAttribution? ReadStockMediaAttribution(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var source = JsonSerializer.Deserialize<StockMediaAsset>(
                json,
                SourceJsonOptions);
            return source is null
                ? null
                : new StockMediaAttribution(
                    source.ProviderAssetId,
                    source.SourceUrl,
                    source.AuthorName,
                    source.AuthorUrl,
                    source.LicenseName,
                    source.LicenseUrl,
                    source.SearchQuery,
                    source.RetrievedAt,
                    source.DownloadedAt);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void DeleteAssetFiles(
        IEnumerable<Asset> assets,
        LocalFileStorage storage)
    {
        foreach (var asset in assets)
        {
            storage.Delete(asset.FilePath);
        }
    }

    private sealed record CreateProjectRequest(
        string Question,
        string? Title,
        Guid? CharacterId,
        bool BurnSubtitles,
        string? Kind);

    private sealed record UpdateRenderOptionsRequest(bool BurnSubtitles);

    private sealed record UpdateSceneRequest(
        string? Narration,
        double? DurationSeconds,
        string? Prompt,
        VisualType? VisualType);

    private sealed record StockMediaAttribution(
        string ProviderAssetId,
        string SourceUrl,
        string? AuthorName,
        string? AuthorUrl,
        string? LicenseName,
        string? LicenseUrl,
        string SearchQuery,
        DateTimeOffset RetrievedAt,
        DateTimeOffset? DownloadedAt);
}

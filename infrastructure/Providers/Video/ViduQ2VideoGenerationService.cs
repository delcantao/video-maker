using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class ViduQ2VideoGenerationService(
    HttpClient httpClient,
    LocalFileStorage storage,
    IOptions<AiVideoGenerationOptions> aiVideoOptions,
    IOptions<WorkerOptions> workerOptions,
    IVideoApiUsageTracker? usageTracker = null) : IVideoGenerationService
{
    private const long MaxInputImageBytes = 14 * 1024 * 1024;
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> AspectRatios =
        ["16:9", "9:16", "3:4", "4:3", "1:1"];
    private static readonly HashSet<string> Resolutions =
        ["540p", "720p", "1080p"];
    private readonly AiVideoGenerationOptions _options = aiVideoOptions.Value;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            throw new ProviderException(
                "A geração de vídeo por IA está desativada.");
        }

        if (string.IsNullOrWhiteSpace(_options.ApiKey))
        {
            throw new ProviderException(
                "A chave do Vidu não foi configurada em " +
                "AiVideoGeneration:ApiKey.");
        }

        var duration = VideoDuration.NormalizeForViduQ2(request.DurationSeconds);
        var resolution = NormalizeResolution(request.Resolution);
        var prompt = NormalizePrompt(request.Prompt);
        var usesFirstFrame = !string.IsNullOrWhiteSpace(
            request.FirstFrameImagePath);
        var model = !string.IsNullOrWhiteSpace(request.Model)
            ? request.Model.Trim()
            : usesFirstFrame
            ? _options.ImageToVideoModel
            : _options.Model;
        var endpoint = usesFirstFrame ? "img2video" : "text2video";
        var usage = await ApiUsageSession.StartAsync(
            usageTracker,
            new ApiUsageStart(
                request.ProjectId,
                request.SceneId,
                ApiProviders.Vidu,
                usesFirstFrame
                    ? ApiOperations.ImageToVideo
                    : ApiOperations.TextToVideo,
                model,
                request.Attempt,
                resolution,
                false),
            cancellationToken);
        try
        {
            return await GenerateCoreAsync(
                request,
                duration,
                resolution,
                prompt,
                usesFirstFrame,
                model,
                endpoint,
                usage,
                cancellationToken);
        }
        catch (OperationCanceledException)
            when (cancellationToken.IsCancellationRequested)
        {
            await usage.CancelAsync();
            throw;
        }
        catch (Exception exception)
        {
            await usage.FailAsync(exception);
            throw;
        }
    }

    private async Task<VideoGenerationResult> GenerateCoreAsync(
        VideoGenerationRequest request,
        int duration,
        string resolution,
        string prompt,
        bool usesFirstFrame,
        string model,
        string endpoint,
        ApiUsageSession usage,
        CancellationToken cancellationToken)
    {
        var body = usesFirstFrame
            ? await CreateImageToVideoBodyAsync(
                request,
                model,
                prompt,
                duration,
                resolution,
                usage.Id,
                cancellationToken)
            : CreateTextToVideoBody(
                request,
                model,
                prompt,
                duration,
                resolution,
                usage.Id);

        using var startResponse = await HttpRetry.SendAsync(
            httpClient,
            () => CreateApiRequest(HttpMethod.Post, endpoint, body),
            _maxAttempts,
            cancellationToken);
        if (!startResponse.IsSuccessStatusCode)
        {
            var exception = CreateError(startResponse.StatusCode);
            await usage.FailAsync(
                exception,
                ProviderUsageCapture.RequestOnly(startResponse));
            throw exception;
        }

        var task = await ReadTaskAsync(startResponse, cancellationToken);
        usage.Capture(CreateUsageCompletion(
            task.TaskId,
            task.Credits,
            duration,
            resolution,
            "created"));
        var creation = await WaitForCreationAsync(
            task.TaskId,
            cancellationToken);
        var relativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "visual.mp4");
        await DownloadVideoAsync(
            creation.Url,
            relativePath,
            cancellationToken);
        await usage.CompleteAsync(
            CreateUsageCompletion(
                task.TaskId,
                creation.Credits ?? task.Credits,
                duration,
                resolution,
                "success"),
            cancellationToken);

        return new VideoGenerationResult
        {
            VideoFilePath = relativePath,
            Provider = "ViduQ2",
            Model = model,
            ExternalJobId = task.TaskId,
            DurationSeconds = duration
        };
    }

    private object CreateTextToVideoBody(
        VideoGenerationRequest request,
        string model,
        string prompt,
        int duration,
        string resolution,
        Guid usageId) =>
        new
        {
            model,
            prompt,
            duration,
            aspect_ratio = NormalizeAspectRatio(request.AspectRatio),
            resolution,
            bgm = false,
            off_peak = false,
            payload = CreatePayload(request, usageId)
        };

    private async Task<object> CreateImageToVideoBodyAsync(
        VideoGenerationRequest request,
        string model,
        string prompt,
        int duration,
        string resolution,
        Guid usageId,
        CancellationToken cancellationToken)
    {
        var relativePath = request.FirstFrameImagePath!;
        var extension = Path.GetExtension(relativePath).ToLowerInvariant();
        var mimeType = extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".webp" => "image/webp",
            _ => throw new ProviderException(
                "O primeiro frame do Vidu deve ser PNG, JPEG ou WebP.")
        };
        var absolutePath = storage.GetAbsolutePath(relativePath);
        if (!File.Exists(absolutePath))
        {
            throw new ProviderException(
                "O arquivo do primeiro frame não foi encontrado.");
        }

        var fileInfo = new FileInfo(absolutePath);
        if (fileInfo.Length > MaxInputImageBytes)
        {
            throw new ProviderException(
                "O primeiro frame do Vidu deve ter no máximo 14 MB.");
        }

        var bytes = await File.ReadAllBytesAsync(
            absolutePath,
            cancellationToken);
        var image = $"data:{mimeType};base64,{Convert.ToBase64String(bytes)}";
        return new
        {
            model,
            images = new[] { image },
            prompt,
            duration,
            resolution,
            bgm = false,
            audio = false,
            off_peak = false,
            payload = CreatePayload(request, usageId)
        };
    }

    private async Task<ViduCreation> WaitForCreationAsync(
        string taskId,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var timeout = TimeSpan.FromMinutes(
            Math.Max(1, _options.TimeoutMinutes));
        var pollInterval = TimeSpan.FromSeconds(
            Math.Max(0, _options.PollIntervalSeconds));
        var endpoint =
            $"tasks/{Uri.EscapeDataString(taskId)}/creations";

        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var response = await HttpRetry.SendAsync(
                httpClient,
                () => CreateApiRequest(HttpMethod.Get, endpoint),
                _maxAttempts,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw CreateError(response.StatusCode);
            }

            await using var responseStream =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                responseStream,
                cancellationToken: cancellationToken);
            var root = document.RootElement;
            var state = root.TryGetProperty("state", out var stateElement)
                ? stateElement.GetString()
                : null;
            if (state?.Equals(
                    "success",
                    StringComparison.OrdinalIgnoreCase) == true)
            {
                return new ViduCreation(
                    ReadCreationUrl(root),
                    ProviderUsageCapture.ReadDecimal(root, "credits"));
            }

            if (state?.Equals(
                    "failed",
                    StringComparison.OrdinalIgnoreCase) == true)
            {
                var errorCode =
                    root.TryGetProperty("err_code", out var errorElement)
                        ? errorElement.GetString()
                        : null;
                var suffix = string.IsNullOrWhiteSpace(errorCode)
                    ? ""
                    : $" Código: {errorCode}.";
                throw new ProviderException(
                    $"O Vidu Q2 não conseguiu gerar o vídeo.{suffix}");
            }

            if (state is not null &&
                !state.Equals("created", StringComparison.OrdinalIgnoreCase) &&
                !state.Equals("queueing", StringComparison.OrdinalIgnoreCase) &&
                !state.Equals("processing", StringComparison.OrdinalIgnoreCase))
            {
                throw new ProviderException(
                    "O Vidu Q2 retornou um estado de geração desconhecido.");
            }

            await Task.Delay(pollInterval, cancellationToken);
        }

        throw new ProviderException(
            "A geração do vídeo no Vidu Q2 excedeu o tempo limite.",
            isTransient: true);
    }

    private async Task DownloadVideoAsync(
        string creationUrl,
        string relativePath,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(
                creationUrl,
                UriKind.Absolute,
                out var uri) ||
            !uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            throw new ProviderException(
                "O Vidu Q2 retornou uma URL de vídeo inválida.");
        }

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () => new HttpRequestMessage(HttpMethod.Get, uri),
            _maxAttempts,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ProviderException(
                "Não foi possível baixar o vídeo gerado pelo Vidu Q2.",
                isTransient: HttpRetry.IsTransient(response.StatusCode));
        }

        var maxBytes = Math.Max(1, _options.MaxDownloadBytes);
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            throw new ProviderException(
                "O vídeo retornado pelo Vidu Q2 excede o tamanho permitido.");
        }

        var absolutePath = storage.PrepareFile(relativePath);
        var partialPath = absolutePath + ".partial";
        try
        {
            await using var input =
                await response.Content.ReadAsStreamAsync(cancellationToken);
            {
                await using var output = new FileStream(
                    partialPath,
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.None,
                    81_920,
                    useAsync: true);
                var buffer = new byte[81_920];
                long totalBytes = 0;
                int read;
                while ((read = await input.ReadAsync(
                           buffer,
                           cancellationToken)) > 0)
                {
                    totalBytes += read;
                    if (totalBytes > maxBytes)
                    {
                        throw new ProviderException(
                            "O vídeo retornado pelo Vidu Q2 excede o tamanho permitido.");
                    }

                    await output.WriteAsync(
                        buffer.AsMemory(0, read),
                        cancellationToken);
                }

                if (totalBytes == 0)
                {
                    throw new ProviderException(
                        "O Vidu Q2 retornou um vídeo vazio.");
                }

                await output.FlushAsync(cancellationToken);
            }

            File.Move(partialPath, absolutePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(partialPath))
            {
                File.Delete(partialPath);
            }
        }
    }

    private HttpRequestMessage CreateApiRequest(
        HttpMethod method,
        string endpoint,
        object? body = null)
    {
        var message = new HttpRequestMessage(method, endpoint);
        message.Headers.Authorization =
            new AuthenticationHeaderValue("Token", _options.ApiKey);
        if (body is not null)
        {
            message.Content = JsonContent.Create(
                body,
                options: JsonOptions);
        }

        return message;
    }

    private static async Task<ViduTask> ReadTaskAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var responseStream =
            await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        if (document.RootElement.TryGetProperty(
                "task_id",
                out var taskId) &&
            !string.IsNullOrWhiteSpace(taskId.GetString()))
        {
            return new ViduTask(
                taskId.GetString()!,
                ProviderUsageCapture.ReadDecimal(
                    document.RootElement,
                    "credits"));
        }

        throw new ProviderException(
            "O Vidu Q2 não retornou o identificador da geração.");
    }

    private static string CreatePayload(
        VideoGenerationRequest request,
        Guid usageId) =>
        JsonSerializer.Serialize(
            new
            {
                videoId = request.ProjectId,
                sceneId = request.SceneId,
                usageId,
                attempt = Math.Max(1, request.Attempt)
            },
            JsonOptions);

    private static ApiUsageCompletion CreateUsageCompletion(
        string taskId,
        decimal? credits,
        int duration,
        string resolution,
        string state) =>
        new()
        {
            ProviderTaskId = taskId,
            CreditsUsed = credits,
            GeneratedSeconds = duration,
            GeneratedItems = 1,
            Resolution = resolution,
            IncludesAudio = false,
            RawUsageJson = JsonSerializer.Serialize(new
            {
                taskId,
                credits,
                duration,
                resolution,
                state
            })
        };

    private static string ReadCreationUrl(JsonElement root)
    {
        if (root.TryGetProperty("creations", out var creations) &&
            creations.ValueKind == JsonValueKind.Array &&
            creations.GetArrayLength() > 0 &&
            creations[0].TryGetProperty("url", out var url) &&
            !string.IsNullOrWhiteSpace(url.GetString()))
        {
            return url.GetString()!;
        }

        throw new ProviderException(
            "O Vidu Q2 concluiu sem retornar o vídeo.");
    }

    private string NormalizeAspectRatio(string value)
    {
        var aspectRatio = string.IsNullOrWhiteSpace(value)
            ? _options.AspectRatio
            : value.Trim();
        if (!AspectRatios.Contains(aspectRatio))
        {
            throw new ProviderException(
                $"O formato {aspectRatio} não é aceito pelo Vidu Q2.");
        }

        return aspectRatio;
    }

    private string NormalizeResolution(string value)
    {
        var resolution = string.IsNullOrWhiteSpace(value)
            ? _options.Resolution
            : value.Trim();
        resolution = resolution.ToLowerInvariant();
        if (!Resolutions.Contains(resolution))
        {
            throw new ProviderException(
                $"A resolução {resolution} não é aceita pelo Vidu Q2.");
        }

        return resolution;
    }

    private static string NormalizePrompt(string value)
    {
        const string suffix =
            " Educational visual, clear composition, natural motion, " +
            "no text, no subtitles, no logos, no watermark.";
        var prompt = string.IsNullOrWhiteSpace(value)
            ? "Educational visual."
            : value.Trim();
        var maxPromptLength = 5_000 - suffix.Length;
        if (prompt.Length > maxPromptLength)
        {
            prompt = prompt[..maxPromptLength];
        }

        return prompt + suffix;
    }

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException(
                    "Não foi possível autenticar na API do Vidu."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                new ProviderException(
                    "O Vidu Q2 rejeitou o prompt ou as configurações do vídeo."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "O Vidu Q2 limitou temporariamente as solicitações.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "O Vidu Q2 está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException(
                "O Vidu Q2 não conseguiu gerar o vídeo.")
        };

    private sealed record ViduTask(string TaskId, decimal? Credits);
    private sealed record ViduCreation(string Url, decimal? Credits);
}

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class GoogleVeoVideoGenerationService(
    HttpClient httpClient,
    LocalFileStorage storage,
    IOptions<AiVideoGenerationOptions> aiVideoOptions,
    IOptions<WorkerOptions> workerOptions,
    IVideoApiUsageTracker? usageTracker = null) : IVideoGenerationService
{
    private const string CloudPlatformScope =
        "https://www.googleapis.com/auth/cloud-platform";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly AiVideoGenerationOptions _options = aiVideoOptions.Value;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<VideoGenerationResult> GenerateAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var duration = VideoDuration.NormalizeForVeo(request.DurationSeconds);
        var resolution = string.IsNullOrWhiteSpace(request.Resolution)
            ? _options.Resolution
            : request.Resolution;
        var operation = string.IsNullOrWhiteSpace(request.FirstFrameImagePath)
            ? ApiOperations.TextToVideo
            : ApiOperations.ImageToVideo;
        var model = string.IsNullOrWhiteSpace(request.Model)
            ? _options.Model
            : request.Model.Trim();
        var usage = await ApiUsageSession.StartAsync(
            usageTracker,
            new ApiUsageStart(
                request.ProjectId,
                request.SceneId,
                ApiProviders.GoogleVeo,
                operation,
                model,
                request.Attempt,
                resolution,
                _options.GenerateAudio),
            cancellationToken);
        try
        {
            return await GenerateCoreAsync(
                request,
                duration,
                resolution,
                model,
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
        string model,
        ApiUsageSession usage,
        CancellationToken cancellationToken)
    {
        var accessToken = await GetAccessTokenAsync(cancellationToken);
        var endpoint = CreateModelEndpoint(
            "predictLongRunning",
            model);
        var instance = await CreateInstanceAsync(request, cancellationToken);
        var body = new
        {
            instances = new[] { instance },
            parameters = new
            {
                aspectRatio = string.IsNullOrWhiteSpace(request.AspectRatio)
                    ? _options.AspectRatio
                    : request.AspectRatio,
                resolution,
                durationSeconds = duration,
                generateAudio = _options.GenerateAudio,
                sampleCount = 1
            }
        };

        using var startResponse = await HttpRetry.SendAsync(
            httpClient,
            () => CreateJsonRequest(endpoint, accessToken, body),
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

        var operationName = await ReadOperationNameAsync(startResponse, cancellationToken);
        usage.Capture(CreateUsageCompletion(
            operationName,
            duration,
            resolution,
            model,
            "started"));
        var stopwatch = Stopwatch.StartNew();
        var timeout = TimeSpan.FromMinutes(Math.Max(1, _options.TimeoutMinutes));
        var pollInterval = TimeSpan.FromSeconds(Math.Max(1, _options.PollIntervalSeconds));
        var pollEndpoint = CreateModelEndpoint(
            "fetchPredictOperation",
            model);

        while (stopwatch.Elapsed < timeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Delay(pollInterval, cancellationToken);
            using var pollResponse = await HttpRetry.SendAsync(
                httpClient,
                () => CreateJsonRequest(
                    pollEndpoint,
                    accessToken,
                    new { operationName }),
                _maxAttempts,
                cancellationToken);
            if (!pollResponse.IsSuccessStatusCode)
            {
                throw CreateError(pollResponse.StatusCode);
            }

            await using var stream = await pollResponse.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(
                stream,
                cancellationToken: cancellationToken);
            var root = document.RootElement;
            if (root.TryGetProperty("error", out _))
            {
                throw new ProviderException("O Google Veo não conseguiu gerar o vídeo.");
            }

            if (!root.TryGetProperty("done", out var done) || !done.GetBoolean())
            {
                continue;
            }

            var result = await SaveCompletedVideoAsync(
                request,
                duration,
                operationName,
                root,
                accessToken,
                model,
                cancellationToken);
            await usage.CompleteAsync(
                CreateUsageCompletion(
                    operationName,
                    duration,
                    resolution,
                    model,
                    "completed"),
                cancellationToken);
            return result;
        }

        throw new ProviderException(
            "A geração do vídeo excedeu o tempo limite.",
            isTransient: true);
    }

    private async Task<object> CreateInstanceAsync(
        VideoGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var prompt = request.Prompt.Trim() +
                     " Educational visual, clear composition, stable camera, natural motion, " +
                     "no text, no subtitles, no logos, no watermark.";
        if (string.IsNullOrWhiteSpace(request.FirstFrameImagePath))
        {
            return new { prompt };
        }

        var extension = Path.GetExtension(request.FirstFrameImagePath).ToLowerInvariant();
        var mimeType = extension switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            _ => throw new ProviderException(
                "O primeiro frame deve ser um arquivo PNG ou JPEG.")
        };
        var absolutePath = storage.GetAbsolutePath(request.FirstFrameImagePath);
        if (!File.Exists(absolutePath))
        {
            throw new ProviderException("O arquivo do primeiro frame não foi encontrado.");
        }

        var fileInfo = new FileInfo(absolutePath);
        if (fileInfo.Length > 20 * 1024 * 1024)
        {
            throw new ProviderException("O primeiro frame deve ter no máximo 20 MB.");
        }

        var bytes = await File.ReadAllBytesAsync(absolutePath, cancellationToken);
        return new
        {
            prompt,
            image = new
            {
                bytesBase64Encoded = Convert.ToBase64String(bytes),
                mimeType
            }
        };
    }

    private async Task<VideoGenerationResult> SaveCompletedVideoAsync(
        VideoGenerationRequest request,
        int duration,
        string operationName,
        JsonElement root,
        string accessToken,
        string model,
        CancellationToken cancellationToken)
    {
        if (!root.TryGetProperty("response", out var response))
        {
            throw new ProviderException("O Google Veo concluiu sem retornar um vídeo.");
        }

        var filteredCount = response.TryGetProperty("raiMediaFilteredCount", out var filtered)
            ? filtered.GetInt32()
            : 0;
        if (!response.TryGetProperty("videos", out var videos) ||
            videos.GetArrayLength() == 0)
        {
            if (filteredCount > 0)
            {
                throw new ProviderException("O provedor bloqueou o prompt visual.");
            }

            throw new ProviderException("O Google Veo concluiu sem retornar um vídeo.");
        }

        var video = videos[0];
        byte[] bytes;
        if (video.TryGetProperty("bytesBase64Encoded", out var base64Element) &&
            !string.IsNullOrWhiteSpace(base64Element.GetString()))
        {
            try
            {
                bytes = Convert.FromBase64String(base64Element.GetString()!);
            }
            catch (FormatException exception)
            {
                throw new ProviderException(
                    "O Google Veo retornou um vídeo inválido.",
                    innerException: exception);
            }
        }
        else if (video.TryGetProperty("gcsUri", out var gcsUriElement) &&
                 !string.IsNullOrWhiteSpace(gcsUriElement.GetString()))
        {
            bytes = await DownloadFromCloudStorageAsync(
                gcsUriElement.GetString()!,
                accessToken,
                cancellationToken);
        }
        else
        {
            throw new ProviderException("O Google Veo não retornou os bytes do vídeo.");
        }

        var relativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "visual.mp4");
        await File.WriteAllBytesAsync(
            storage.PrepareFile(relativePath),
            bytes,
            cancellationToken);
        return new VideoGenerationResult
        {
            VideoFilePath = relativePath,
            Provider = "GoogleVeo",
            Model = model,
            ExternalJobId = operationName,
            DurationSeconds = duration
        };
    }

    private async Task<byte[]> DownloadFromCloudStorageAsync(
        string gcsUri,
        string accessToken,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(gcsUri, UriKind.Absolute, out var uri) ||
            !uri.Scheme.Equals("gs", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(uri.Host))
        {
            throw new ProviderException("O Google Veo retornou um caminho de vídeo inválido.");
        }

        var objectName = uri.AbsolutePath.TrimStart('/');
        var endpoint =
            $"https://storage.googleapis.com/storage/v1/b/{Uri.EscapeDataString(uri.Host)}" +
            $"/o/{Uri.EscapeDataString(objectName)}?alt=media";
        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Get, endpoint);
                message.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", accessToken);
                return message;
            },
            _maxAttempts,
            cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new ProviderException("Não foi possível baixar o vídeo gerado no Google Cloud.");
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        try
        {
            var credential = await GoogleCredential.GetApplicationDefaultAsync(cancellationToken);
            if (credential.IsCreateScopedRequired)
            {
                credential = credential.CreateScoped(CloudPlatformScope);
            }

            return await credential.UnderlyingCredential.GetAccessTokenForRequestAsync(
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            throw new ProviderException(
                "Não foi possível autenticar no Google Cloud.",
                innerException: exception);
        }
    }

    private string CreateModelEndpoint(
        string operation,
        string modelName)
    {
        var location = Uri.EscapeDataString(_options.Location);
        var projectId = Uri.EscapeDataString(_options.GoogleProjectId);
        var model = Uri.EscapeDataString(modelName);
        return
            $"https://{location}-aiplatform.googleapis.com/v1/projects/{projectId}" +
            $"/locations/{location}/publishers/google/models/{model}:{operation}";
    }

    private static HttpRequestMessage CreateJsonRequest(
        string endpoint,
        string accessToken,
        object body)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        message.Content = JsonContent.Create(body, options: JsonOptions);
        return message;
    }

    private static async Task<string> ReadOperationNameAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        if (document.RootElement.TryGetProperty("name", out var name) &&
            !string.IsNullOrWhiteSpace(name.GetString()))
        {
            return name.GetString()!;
        }

        throw new ProviderException(
            "O Google Veo não retornou o identificador da operação.");
    }

    private ApiUsageCompletion CreateUsageCompletion(
        string operationName,
        int duration,
        string resolution,
        string model,
        string state) =>
        new()
        {
            ProviderTaskId = operationName,
            Model = model,
            GeneratedSeconds = duration,
            GeneratedItems = 1,
            Resolution = resolution,
            IncludesAudio = _options.GenerateAudio,
            RawUsageJson = JsonSerializer.Serialize(new
            {
                operationName,
                duration,
                resolution,
                includesAudio = _options.GenerateAudio,
                state
            })
        };

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException("Não foi possível autenticar no Google Cloud."),
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity =>
                new ProviderException("O Google Veo rejeitou o prompt ou as configurações do vídeo."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "O Google Veo limitou temporariamente as solicitações.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "O Google Veo está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException("O Google Veo não conseguiu gerar o vídeo.")
        };
}

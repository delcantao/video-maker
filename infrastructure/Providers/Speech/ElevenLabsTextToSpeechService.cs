using System.Net;
using System.Net.Http.Json;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class ElevenLabsTextToSpeechService(
    HttpClient httpClient,
    LocalFileStorage storage,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions,
    IVideoApiUsageTracker? usageTracker = null) : ITextToSpeechService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly SpeechProviderOptions _options = aiOptions.Value.Speech;
    private readonly int _maxAttempts = Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<SpeechGenerationResult> GenerateAsync(
        SpeechGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var model = string.IsNullOrWhiteSpace(request.Model)
            ? _options.Model
            : request.Model.Trim();
        var usage = await ApiUsageSession.StartAsync(
            usageTracker,
            new ApiUsageStart(
                request.ProjectId,
                request.SceneId,
                ApiProviders.ElevenLabs,
                ApiOperations.TextToSpeech,
                model,
                request.Attempt),
            cancellationToken);
        try
        {
            return await GenerateCoreAsync(
                request,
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

    private async Task<SpeechGenerationResult> GenerateCoreAsync(
        SpeechGenerationRequest request,
        string model,
        ApiUsageSession usage,
        CancellationToken cancellationToken)
    {
        var body = new Dictionary<string, object?>
        {
            ["text"] = request.Text,
            ["model_id"] = model,
            ["language_code"] = _options.LanguageCode,
            ["voice_settings"] = new
            {
                stability = _options.Stability,
                similarity_boost = _options.SimilarityBoost,
                style = _options.Style,
                use_speaker_boost = _options.SpeakerBoost,
                speed = _options.Speed
            }
        };
        if (!model.Equals("eleven_v3", StringComparison.OrdinalIgnoreCase))
        {
            if (NullIfBlank(request.PreviousText) is { } previousText)
            {
                body["previous_text"] = previousText;
            }

            if (NullIfBlank(request.NextText) is { } nextText)
            {
                body["next_text"] = nextText;
            }
        }
        var voiceId =
            request.VoiceProvider?.Equals(
                _options.Provider,
                StringComparison.OrdinalIgnoreCase) == true &&
            !string.IsNullOrWhiteSpace(request.VoiceId)
                ? request.VoiceId.Trim()
                : _options.VoiceId;
        var endpoint =
            $"text-to-speech/{Uri.EscapeDataString(voiceId)}/with-timestamps" +
            $"?output_format={Uri.EscapeDataString(_options.OutputFormat)}";

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
                message.Headers.Add("xi-api-key", _options.ApiKey);
                message.Content = JsonContent.Create(body, options: JsonOptions);
                return message;
            },
            _maxAttempts,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var exception = CreateError(response.StatusCode);
            await usage.FailAsync(
                exception,
                CaptureUsage(response, null, model));
            throw exception;
        }
        usage.Capture(CaptureUsage(response, null, model));

        await using var responseStream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        var root = document.RootElement;
        if (!root.TryGetProperty("audio_base64", out var audioElement) ||
            string.IsNullOrWhiteSpace(audioElement.GetString()))
        {
            throw new ProviderException("O ElevenLabs não retornou o áudio esperado.");
        }

        byte[] audioBytes;
        try
        {
            audioBytes = Convert.FromBase64String(audioElement.GetString()!);
        }
        catch (FormatException exception)
        {
            throw new ProviderException(
                "O ElevenLabs retornou um arquivo de áudio inválido.",
                innerException: exception);
        }

        var alignmentElement = root.TryGetProperty("alignment", out var originalAlignment)
            ? originalAlignment
            : root.TryGetProperty("normalized_alignment", out var normalizedAlignment)
                ? normalizedAlignment
                : throw new ProviderException("O ElevenLabs não retornou os timestamps da narração.");
        var alignment = ConvertAlignment(alignmentElement);
        if (alignment.Count == 0)
        {
            throw new ProviderException("O ElevenLabs retornou timestamps vazios.");
        }

        var audioRelativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "narration" + GetFileExtension(_options.OutputFormat));
        var alignmentRelativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "alignment.json");
        await File.WriteAllBytesAsync(
            storage.PrepareFile(audioRelativePath),
            audioBytes,
            cancellationToken);
        await File.WriteAllTextAsync(
            storage.PrepareFile(alignmentRelativePath),
            BuildAlignmentDiagnosticJson(root),
            cancellationToken);
        var duration = alignment.Max(x => x.EndSeconds);
        await usage.CompleteAsync(
            CaptureUsage(response, duration, model),
            cancellationToken);

        return new SpeechGenerationResult
        {
            AudioFilePath = audioRelativePath,
            AlignmentFilePath = alignmentRelativePath,
            DurationSeconds = duration,
            Alignment = alignment,
            Provider = "ElevenLabs",
            Model = model
        };
    }

    private static IReadOnlyList<SpeechAlignmentItem> ConvertAlignment(JsonElement alignment)
    {
        if (!alignment.TryGetProperty("characters", out var charactersElement) ||
            !alignment.TryGetProperty(
                "character_start_times_seconds",
                out var startsElement) ||
            !alignment.TryGetProperty(
                "character_end_times_seconds",
                out var endsElement))
        {
            return [];
        }

        var characters = charactersElement
            .EnumerateArray()
            .Select(x => x.GetString() ?? "")
            .ToArray();
        var starts = startsElement.EnumerateArray().Select(x => x.GetDouble()).ToArray();
        var ends = endsElement.EnumerateArray().Select(x => x.GetDouble()).ToArray();
        var count = Math.Min(characters.Length, Math.Min(starts.Length, ends.Length));
        var results = new List<SpeechAlignmentItem>();
        var word = new StringBuilder();
        var wordStart = 0d;
        var wordEnd = 0d;

        for (var index = 0; index < count; index++)
        {
            var character = characters[index];
            if (string.IsNullOrWhiteSpace(character))
            {
                AddWord(results, word, wordStart, wordEnd);
                continue;
            }

            if (word.Length == 0)
            {
                wordStart = starts[index];
            }

            word.Append(character);
            wordEnd = ends[index];
        }

        AddWord(results, word, wordStart, wordEnd);
        return results;
    }

    private static void AddWord(
        ICollection<SpeechAlignmentItem> results,
        StringBuilder word,
        double start,
        double end)
    {
        if (word.Length == 0)
        {
            return;
        }

        results.Add(new SpeechAlignmentItem
        {
            Text = word.ToString(),
            StartSeconds = Math.Round(start, 3),
            EndSeconds = Math.Round(end, 3)
        });
        word.Clear();
    }

    private static string BuildAlignmentDiagnosticJson(JsonElement root)
    {
        var alignment = root.TryGetProperty("alignment", out var original)
            ? original.GetRawText()
            : "null";
        var normalized = root.TryGetProperty("normalized_alignment", out var value)
            ? value.GetRawText()
            : "null";
        return $"{{\"alignment\":{alignment},\"normalized_alignment\":{normalized}}}";
    }

    private static string GetFileExtension(string outputFormat)
    {
        var codec = outputFormat.Split('_', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()
            ?.ToLowerInvariant();
        return codec switch
        {
            "wav" => ".wav",
            "pcm" => ".pcm",
            "opus" => ".opus",
            "ulaw" => ".ulaw",
            "alaw" => ".alaw",
            _ => ".mp3"
        };
    }

    private static string? NullIfBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    private ApiUsageCompletion CaptureUsage(
        HttpResponseMessage response,
        double? durationSeconds,
        string model)
    {
        var characterCost = ProviderUsageCapture.Header(
            response.Headers,
            "character-cost");
        var credits = decimal.TryParse(
            characterCost,
            NumberStyles.Number,
            CultureInfo.InvariantCulture,
            out var parsedCredits)
            ? parsedCredits
            : (decimal?)null;
        var requestId = ProviderUsageCapture.Header(
            response.Headers,
            "request-id");
        var traceId = ProviderUsageCapture.Header(
            response.Headers,
            "x-trace-id");
        return new ApiUsageCompletion
        {
            ProviderRequestId = requestId,
            Model = model,
            CreditsUsed = credits,
            GeneratedSeconds = durationSeconds.HasValue
                ? (decimal)durationSeconds.Value
                : null,
            RawUsageJson = JsonSerializer.Serialize(new
            {
                characterCost = credits,
                traceId
            })
        };
    }

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException("Não foi possível autenticar no ElevenLabs."),
            HttpStatusCode.UnprocessableEntity =>
                new ProviderException("O ElevenLabs rejeitou o texto ou as configurações da voz."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "O ElevenLabs limitou temporariamente as solicitações.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "O ElevenLabs está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException("O ElevenLabs não conseguiu gerar a narração.")
        };
}

using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure.Costs;

namespace VideoMaker.Infrastructure;

public sealed class GoogleTextToSpeechService(
    HttpClient httpClient,
    LocalFileStorage storage,
    IOptions<AiProviderOptions> aiOptions,
    IOptions<WorkerOptions> workerOptions,
    IGoogleCloudAccessTokenProvider accessTokens,
    IVideoApiUsageTracker? usageTracker = null) : ITextToSpeechService
{
    private const string Endpoint = "v1beta1/text:synthesize";
    private const string WaveEncoding = "LINEAR16";
    private const int WaveHeaderSize = 12;
    private const int ChunkHeaderSize = 8;
    private static readonly JsonSerializerOptions JsonOptions =
        new(JsonSerializerDefaults.Web)
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };
    private static readonly Regex WordPattern = new(
        @"\S+",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly SpeechProviderOptions _options = aiOptions.Value.Speech;
    private readonly int _maxAttempts =
        Math.Max(1, workerOptions.Value.MaxAttempts);

    public async Task<SpeechGenerationResult> GenerateAsync(
        SpeechGenerationRequest request,
        CancellationToken cancellationToken)
    {
        var voiceName = ResolveVoiceName(request);
        var model = ResolveModel(voiceName, request.Model);
        var usage = await ApiUsageSession.StartAsync(
            usageTracker,
            new ApiUsageStart(
                request.ProjectId,
                request.SceneId,
                ApiProviders.GoogleTts,
                ApiOperations.TextToSpeech,
                model,
                request.Attempt),
            cancellationToken);

        try
        {
            return await GenerateCoreAsync(
                request,
                voiceName,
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
        string voiceName,
        string model,
        ApiUsageSession usage,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Text))
        {
            throw new ProviderException(
                "Não há texto para gerar a narração no Google TTS.");
        }

        var markedInput = CreateMarkedSsml(request.Text);
        if (markedInput.Words.Count == 0)
        {
            throw new ProviderException(
                "O texto da narração não contém palavras válidas.");
        }

        var body = new
        {
            input = new { ssml = markedInput.Ssml },
            voice = new
            {
                languageCode = _options.LanguageCode,
                name = voiceName
            },
            audioConfig = new
            {
                audioEncoding = WaveEncoding,
                speakingRate = _options.Speed
            },
            enableTimePointing = new[] { "SSML_MARK" }
        };
        var accessToken = await accessTokens.GetAccessTokenAsync(
            cancellationToken);

        using var response = await HttpRetry.SendAsync(
            httpClient,
            () =>
            {
                var message = new HttpRequestMessage(
                    HttpMethod.Post,
                    Endpoint);
                message.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", accessToken);
                message.Content = JsonContent.Create(
                    body,
                    options: JsonOptions);
                return message;
            },
            _maxAttempts,
            cancellationToken);

        var billableCharacters = CountBillableCharacters(request.Text);
        var partialUsage = CaptureUsage(
            response,
            model,
            voiceName,
            billableCharacters,
            durationSeconds: null);
        usage.Capture(partialUsage);
        if (!response.IsSuccessStatusCode)
        {
            var exception = CreateError(response.StatusCode);
            await usage.FailAsync(exception, partialUsage);
            throw exception;
        }

        await using var responseStream = await response.Content
            .ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            responseStream,
            cancellationToken: cancellationToken);
        var root = document.RootElement;
        var audioBytes = ReadAudio(root);
        var duration = ReadWaveDuration(audioBytes);
        var timepoints = ReadTimepoints(root);
        var alignment = CreateAlignment(
            markedInput.Words,
            timepoints,
            duration);

        var audioRelativePath = storage.GetSceneFile(
            request.ProjectId,
            request.SceneId,
            "narration.wav");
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
            JsonSerializer.Serialize(
                new
                {
                    provider = ApiProviders.GoogleTts,
                    model,
                    voiceName,
                    languageCode = _options.LanguageCode,
                    durationSeconds = duration,
                    timepoints,
                    alignment
                },
                JsonOptions),
            cancellationToken);

        await usage.CompleteAsync(
            CaptureUsage(
                response,
                model,
                voiceName,
                billableCharacters,
                duration),
            cancellationToken);
        return new SpeechGenerationResult
        {
            AudioFilePath = audioRelativePath,
            AlignmentFilePath = alignmentRelativePath,
            DurationSeconds = duration,
            Alignment = alignment,
            Provider = ApiProviders.GoogleTts,
            Model = model
        };
    }

    private string ResolveVoiceName(SpeechGenerationRequest request) =>
        request.VoiceProvider?.Equals(
            ApiProviders.GoogleTts,
            StringComparison.OrdinalIgnoreCase) == true &&
        !string.IsNullOrWhiteSpace(request.VoiceId)
            ? request.VoiceId.Trim()
            : _options.VoiceId.Trim();

    internal static string ResolveModel(
        string voiceName,
        string? configuredModel)
    {
        if (voiceName.Contains(
                "Chirp3-HD",
                StringComparison.OrdinalIgnoreCase))
        {
            return "Chirp3-HD";
        }

        if (voiceName.Contains(
                "Neural2",
                StringComparison.OrdinalIgnoreCase))
        {
            return "Neural2";
        }

        if (voiceName.Contains(
                "Wavenet",
                StringComparison.OrdinalIgnoreCase))
        {
            return "WaveNet";
        }

        if (voiceName.Contains(
                "Studio",
                StringComparison.OrdinalIgnoreCase))
        {
            return "Studio";
        }

        if (voiceName.Contains(
                "Polyglot",
                StringComparison.OrdinalIgnoreCase))
        {
            return "Polyglot";
        }

        if (voiceName.Contains(
                "Standard",
                StringComparison.OrdinalIgnoreCase))
        {
            return "Standard";
        }

        return string.IsNullOrWhiteSpace(configuredModel)
            ? voiceName
            : configuredModel.Trim();
    }

    internal static MarkedSpeechInput CreateMarkedSsml(string text)
    {
        var words = WordPattern
            .Matches(text)
            .Select(match => match.Value)
            .ToArray();
        var builder = new StringBuilder("<speak>");
        for (var index = 0; index < words.Length; index++)
        {
            builder.Append("<mark name=\"w");
            builder.Append(index);
            builder.Append("\"/>");
            builder.Append(EscapeXml(words[index]));
            if (index < words.Length - 1)
            {
                builder.Append(' ');
            }
        }

        builder.Append("</speak>");
        return new MarkedSpeechInput(builder.ToString(), words);
    }

    private static string EscapeXml(string value) =>
        value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&apos;", StringComparison.Ordinal);

    private static byte[] ReadAudio(JsonElement root)
    {
        if (!root.TryGetProperty("audioContent", out var audioElement) ||
            string.IsNullOrWhiteSpace(audioElement.GetString()))
        {
            throw new ProviderException(
                "O Google TTS não retornou o áudio esperado.");
        }

        try
        {
            return Convert.FromBase64String(audioElement.GetString()!);
        }
        catch (FormatException exception)
        {
            throw new ProviderException(
                "O Google TTS retornou um arquivo de áudio inválido.",
                innerException: exception);
        }
    }

    internal static double ReadWaveDuration(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < WaveHeaderSize ||
            !bytes[..4].SequenceEqual("RIFF"u8) ||
            !bytes.Slice(8, 4).SequenceEqual("WAVE"u8))
        {
            throw new ProviderException(
                "O Google TTS retornou áudio sem cabeçalho WAV válido.");
        }

        var offset = WaveHeaderSize;
        uint averageBytesPerSecond = 0;
        uint dataLength = 0;
        while (offset + ChunkHeaderSize <= bytes.Length)
        {
            var chunkName = bytes.Slice(offset, 4);
            var chunkLength = BinaryPrimitives.ReadUInt32LittleEndian(
                bytes.Slice(offset + 4, 4));
            var contentOffset = offset + ChunkHeaderSize;
            if (chunkLength > int.MaxValue ||
                contentOffset + (long)chunkLength > bytes.Length)
            {
                throw new ProviderException(
                    "O Google TTS retornou um arquivo WAV truncado.");
            }

            if (chunkName.SequenceEqual("fmt "u8) && chunkLength >= 12)
            {
                averageBytesPerSecond =
                    BinaryPrimitives.ReadUInt32LittleEndian(
                        bytes.Slice(contentOffset + 8, 4));
            }
            else if (chunkName.SequenceEqual("data"u8))
            {
                dataLength = chunkLength;
            }

            offset = checked(
                contentOffset +
                (int)chunkLength +
                ((int)chunkLength & 1));
        }

        if (averageBytesPerSecond == 0 || dataLength == 0)
        {
            throw new ProviderException(
                "O Google TTS retornou um arquivo WAV sem dados de áudio.");
        }

        return Math.Round(
            dataLength / (double)averageBytesPerSecond,
            3);
    }

    private static IReadOnlyDictionary<string, double> ReadTimepoints(
        JsonElement root)
    {
        if (!root.TryGetProperty("timepoints", out var timepointsElement) ||
            timepointsElement.ValueKind != JsonValueKind.Array)
        {
            return new Dictionary<string, double>(
                StringComparer.Ordinal);
        }

        var timepoints = new Dictionary<string, double>(
            StringComparer.Ordinal);
        foreach (var item in timepointsElement.EnumerateArray())
        {
            if (!item.TryGetProperty("markName", out var nameElement) ||
                !item.TryGetProperty("timeSeconds", out var secondsElement) ||
                string.IsNullOrWhiteSpace(nameElement.GetString()) ||
                !secondsElement.TryGetDouble(out var seconds))
            {
                continue;
            }

            timepoints[nameElement.GetString()!] = Math.Max(0, seconds);
        }

        return timepoints;
    }

    internal static IReadOnlyList<SpeechAlignmentItem> CreateAlignment(
        IReadOnlyList<string> words,
        IReadOnlyDictionary<string, double> timepoints,
        double duration)
    {
        if (words.Count == 0)
        {
            return [];
        }

        var hasAllTimepoints = Enumerable.Range(0, words.Count)
            .All(index => timepoints.ContainsKey($"w{index}"));
        var starts = hasAllTimepoints
            ? Enumerable.Range(0, words.Count)
                .Select(index =>
                    Math.Clamp(timepoints[$"w{index}"], 0, duration))
                .ToArray()
            : Enumerable.Range(0, words.Count)
                .Select(index => duration * index / words.Count)
                .ToArray();

        return words.Select((word, index) =>
        {
            var start = starts[index];
            var end = index + 1 < starts.Length
                ? Math.Max(start, starts[index + 1])
                : Math.Max(start, duration);
            return new SpeechAlignmentItem
            {
                Text = word,
                StartSeconds = Math.Round(start, 3),
                EndSeconds = Math.Round(end, 3)
            };
        }).ToArray();
    }

    private static int CountBillableCharacters(string text) =>
        text.EnumerateRunes().Count() + "<speak></speak>".Length;

    private static ApiUsageCompletion CaptureUsage(
        HttpResponseMessage response,
        string model,
        string voiceName,
        int billableCharacters,
        double? durationSeconds) =>
        new()
        {
            ProviderRequestId =
                ProviderUsageCapture.Header(
                    response.Headers,
                    "x-request-id") ??
                ProviderUsageCapture.Header(
                    response.Headers,
                    "x-guploader-uploadid"),
            Model = model,
            CreditsUsed = billableCharacters,
            GeneratedSeconds = durationSeconds.HasValue
                ? (decimal)durationSeconds.Value
                : null,
            RawUsageJson = JsonSerializer.Serialize(
                new
                {
                    billableCharacters,
                    voiceName,
                    audioEncoding = WaveEncoding
                })
        };

    private static ProviderException CreateError(HttpStatusCode statusCode) =>
        statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new ProviderException(
                    "A credencial do Google Cloud não possui acesso ao " +
                    "Text-to-Speech. Habilite a API e revise as permissões."),
            HttpStatusCode.BadRequest =>
                new ProviderException(
                    "O Google TTS rejeitou o texto, a voz ou o idioma configurado."),
            HttpStatusCode.TooManyRequests =>
                new ProviderException(
                    "O Google TTS atingiu temporariamente a quota da conta.",
                    isTransient: true),
            _ when (int)statusCode >= 500 =>
                new ProviderException(
                    "O Google TTS está temporariamente indisponível.",
                    isTransient: true),
            _ => new ProviderException(
                "O Google TTS não conseguiu gerar a narração.")
        };
}

public sealed record MarkedSpeechInput(
    string Ssml,
    IReadOnlyList<string> Words);

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class GoogleTextToSpeechServiceTests
{
    [Fact]
    public async Task SendsMarkedSsmlAndUsesReturnedTimepoints()
    {
        var handler = new GoogleTtsHandler(
            CreateWave(durationSeconds: 1.2),
            new Dictionary<string, double>
            {
                ["w0"] = 0,
                ["w1"] = 0.45,
                ["w2"] = 0.8
            });
        var root = CreateStorageRoot();
        try
        {
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri(
                    "https://texttospeech.googleapis.com/")
            };
            var service = CreateService(client, root);

            var result = await service.GenerateAsync(
                new SpeechGenerationRequest
                {
                    ProjectId = Guid.NewGuid(),
                    SceneId = Guid.NewGuid(),
                    Text = "Olá & até.",
                    VoiceProvider = ApiProviders.GoogleTts,
                    VoiceId = "pt-BR-Neural2-C",
                    Model = "modelo-antigo"
                },
                CancellationToken.None);

            Assert.Equal(ApiProviders.GoogleTts, result.Provider);
            Assert.Equal("Neural2", result.Model);
            Assert.Equal(1.2, result.DurationSeconds, precision: 3);
            Assert.Equal(3, result.Alignment.Count);
            Assert.Equal("Olá", result.Alignment[0].Text);
            Assert.Equal(0.45, result.Alignment[0].EndSeconds, precision: 3);
            Assert.Equal(1.2, result.Alignment[2].EndSeconds, precision: 3);
            Assert.Equal(
                "Bearer",
                handler.Authorization?.Scheme);
            Assert.Equal(
                "test-access-token",
                handler.Authorization?.Parameter);
            Assert.Equal(
                "/v1beta1/text:synthesize",
                handler.RequestUri?.AbsolutePath);

            using var request = JsonDocument.Parse(handler.RequestBody!);
            var body = request.RootElement;
            Assert.Equal(
                "pt-BR-Neural2-C",
                body.GetProperty("voice").GetProperty("name").GetString());
            Assert.Equal(
                "pt-BR",
                body.GetProperty("voice")
                    .GetProperty("languageCode")
                    .GetString());
            Assert.Equal(
                "LINEAR16",
                body.GetProperty("audioConfig")
                    .GetProperty("audioEncoding")
                    .GetString());
            Assert.Equal(
                1.08,
                body.GetProperty("audioConfig")
                    .GetProperty("speakingRate")
                    .GetDouble(),
                precision: 2);
            var ssml = body.GetProperty("input")
                .GetProperty("ssml")
                .GetString();
            Assert.Contains("<mark name=\"w0\"/>Olá", ssml);
            Assert.Contains("&amp;", ssml);
            Assert.Equal(
                "SSML_MARK",
                body.GetProperty("enableTimePointing")[0].GetString());
            Assert.True(File.Exists(
                Path.Combine(
                    root,
                    result.AudioFilePath.Replace(
                        '/',
                        Path.DirectorySeparatorChar))));
        }
        finally
        {
            DeleteStorageRoot(root);
        }
    }

    [Fact]
    public async Task FallsBackToProportionalAlignmentWithoutTimepoints()
    {
        var handler = new GoogleTtsHandler(
            CreateWave(durationSeconds: 1.5),
            new Dictionary<string, double>());
        var root = CreateStorageRoot();
        try
        {
            using var client = new HttpClient(handler)
            {
                BaseAddress = new Uri(
                    "https://texttospeech.googleapis.com/")
            };
            var service = CreateService(
                client,
                root,
                voiceId: "pt-BR-Chirp3-HD-Achernar",
                model: "Chirp3-HD");

            var result = await service.GenerateAsync(
                new SpeechGenerationRequest
                {
                    ProjectId = Guid.NewGuid(),
                    SceneId = Guid.NewGuid(),
                    Text = "Uma voz natural"
                },
                CancellationToken.None);

            Assert.Equal("Chirp3-HD", result.Model);
            Assert.Equal(0.5, result.Alignment[0].EndSeconds, precision: 3);
            Assert.Equal(1.0, result.Alignment[1].EndSeconds, precision: 3);
            Assert.Equal(1.5, result.Alignment[2].EndSeconds, precision: 3);
        }
        finally
        {
            DeleteStorageRoot(root);
        }
    }

    private static GoogleTextToSpeechService CreateService(
        HttpClient client,
        string root,
        string voiceId = "pt-BR-Neural2-A",
        string model = "Neural2") =>
        new(
            client,
            new LocalFileStorage(
                Options.Create(new AssetStorageOptions
                {
                    RootPath = root
                })),
            Options.Create(new AiProviderOptions
            {
                Speech = new SpeechProviderOptions
                {
                    Provider = ApiProviders.GoogleTts,
                    Model = model,
                    VoiceId = voiceId,
                    LanguageCode = "pt-BR",
                    Speed = 1.08
                }
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }),
            new FakeAccessTokenProvider());

    private static byte[] CreateWave(double durationSeconds)
    {
        const int sampleRate = 16_000;
        const short channels = 1;
        const short bitsPerSample = 16;
        var dataLength = (int)(
            sampleRate *
            durationSeconds *
            channels *
            (bitsPerSample / 8));
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(
            stream,
            Encoding.ASCII,
            leaveOpen: true);
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write(channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * (bitsPerSample / 8));
        writer.Write((short)(channels * (bitsPerSample / 8)));
        writer.Write(bitsPerSample);
        writer.Write("data"u8);
        writer.Write(dataLength);
        writer.Write(new byte[dataLength]);
        writer.Flush();
        return stream.ToArray();
    }

    private static string CreateStorageRoot() =>
        Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));

    private static void DeleteStorageRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class FakeAccessTokenProvider :
        IGoogleCloudAccessTokenProvider
    {
        public Task<string> GetAccessTokenAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult("test-access-token");
    }

    private sealed class GoogleTtsHandler(
        byte[] audio,
        IReadOnlyDictionary<string, double> timepoints) :
        HttpMessageHandler
    {
        public AuthenticationHeaderValue? Authorization { get; private set; }
        public Uri? RequestUri { get; private set; }
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization;
            RequestUri = request.RequestUri;
            RequestBody = await request.Content!.ReadAsStringAsync(
                cancellationToken);
            var body = JsonSerializer.Serialize(new
            {
                audioContent = Convert.ToBase64String(audio),
                timepoints = timepoints.Select(item => new
                {
                    markName = item.Key,
                    timeSeconds = item.Value
                })
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    body,
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}

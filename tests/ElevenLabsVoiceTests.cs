using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class ElevenLabsVoiceTests
{
    [Fact]
    public async Task UsesCharacterVoiceAndFallsBackForAnotherProvider()
    {
        var handler = new ElevenLabsHandler();
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.elevenlabs.io/v1/")
        };
        var root = Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ElevenLabsTextToSpeechService(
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
                        Provider = "ElevenLabs",
                        ApiKey = "test-only",
                        Model = "test-model",
                        VoiceId = "default-voice"
                    }
                }),
                Options.Create(new WorkerOptions { MaxAttempts = 1 }));

            await service.GenerateAsync(
                Request("ElevenLabs", "character-voice"),
                CancellationToken.None);
            await service.GenerateAsync(
                Request("Outro", "unsupported-voice"),
                CancellationToken.None);

            Assert.Contains(
                "/character-voice/with-timestamps",
                handler.RequestUris[0].AbsolutePath);
            Assert.Contains(
                "/default-voice/with-timestamps",
                handler.RequestUris[1].AbsolutePath);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task OmitsUnsupportedContextForElevenV3()
    {
        var handler = new ElevenLabsHandler();
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.elevenlabs.io/v1/")
        };
        var root = Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));
        try
        {
            var service = new ElevenLabsTextToSpeechService(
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
                        Provider = "ElevenLabs",
                        ApiKey = "test-only",
                        Model = "eleven_v3",
                        VoiceId = "voice",
                        Speed = 1.08
                    }
                }),
                Options.Create(new WorkerOptions { MaxAttempts = 1 }));
            var request = Request("ElevenLabs", "voice");
            request.PreviousText = "Texto anterior";
            request.NextText = "Texto seguinte";

            await service.GenerateAsync(request, CancellationToken.None);

            using var body = JsonDocument.Parse(handler.RequestBodies.Single());
            Assert.False(body.RootElement.TryGetProperty(
                "previous_text",
                out _));
            Assert.False(body.RootElement.TryGetProperty(
                "next_text",
                out _));
            Assert.Equal(
                1.08,
                body.RootElement
                    .GetProperty("voice_settings")
                    .GetProperty("speed")
                    .GetDouble(),
                precision: 2);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    private static SpeechGenerationRequest Request(
        string voiceProvider,
        string voiceId) => new()
    {
        ProjectId = Guid.NewGuid(),
        SceneId = Guid.NewGuid(),
        Text = "Oi",
        VoiceProvider = voiceProvider,
        VoiceId = voiceId
    };

    private sealed class ElevenLabsHandler : HttpMessageHandler
    {
        public List<Uri> RequestUris { get; } = [];
        public List<string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestUris.Add(request.RequestUri!);
            RequestBodies.Add(
                await request.Content!.ReadAsStringAsync(
                    cancellationToken));
            var body = JsonSerializer.Serialize(new
            {
                audio_base64 = Convert.ToBase64String([1, 2, 3]),
                alignment = new
                {
                    characters = new[] { "O", "i" },
                    character_start_times_seconds = new[] { 0d, 0.1d },
                    character_end_times_seconds = new[] { 0.1d, 0.2d }
                }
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

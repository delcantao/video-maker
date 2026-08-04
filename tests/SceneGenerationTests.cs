using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;

namespace VideoMaker.Tests;

public sealed class SceneGenerationTests
{
    [Fact]
    public async Task ScriptPromptIncludesSelectedCharacterIdentity()
    {
        var handler = new ScriptResponseHandler();
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.openai.com/v1/")
        };
        var service = new OpenAiTextGenerationService(
            client,
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions
                {
                    Provider = "OpenAI",
                    Model = "test-model",
                    ApiKey = "test-only"
                }
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));

        var generated = await service.GenerateScriptAsync(
            new ScriptGenerationRequest
            {
                OriginalQuestion = "Como funciona?",
                CharacterSystemPrompt =
                    "IDENTIDADE-ÚNICA: narre a partir do Brasil."
            },
            CancellationToken.None);

        using var body = JsonDocument.Parse(handler.RequestBody!);
        var input = body.RootElement.GetProperty("input");
        var systemPrompt = input[0].GetProperty("content").GetString()!;
        var userPrompt = input[1].GetProperty("content").GetString()!;

        Assert.Contains("[REGRAS GERAIS DE QUALIDADE]", systemPrompt);
        Assert.Contains("[ESTRUTURA NARRATIVA]", systemPrompt);
        Assert.Contains(
            "[TÍTULO DO VÍDEO E DA THUMBNAIL]",
            systemPrompt);
        Assert.Contains(
            "Condense a ideia mais interessante do roteiro",
            systemPrompt);
        Assert.Contains(
            "[IDENTIDADE E COMPORTAMENTO DO PERSONAGEM]",
            systemPrompt);
        Assert.Contains("IDENTIDADE-ÚNICA", systemPrompt);
        Assert.Contains(
            "[RESTRIÇÕES DE FACTUALIDADE, LINGUAGEM E FORMATO]",
            systemPrompt);
        Assert.Contains("[DADOS DA SOLICITAÇÃO DO USUÁRIO]", userPrompt);
        Assert.Contains(
            "sem uma segunda geração de texto",
            userPrompt);
        Assert.Contains("Quantidade aproximada: 165 palavras", userPrompt);
        Assert.Contains("Introdução: 5% a 10%", userPrompt);
        Assert.Contains("gancho, ter no máximo 14 palavras", systemPrompt);
        Assert.Contains("frases de 8 a 16 palavras", systemPrompt);
        Assert.Equal("Título", generated.Title);
        Assert.Equal(
            "Uma descrição curta e útil.",
            generated.YouTubeDescription);
        Assert.Contains("#InaêResponde", generated.YouTubeHashtags);
        var scriptSchema = body.RootElement
            .GetProperty("text")
            .GetProperty("format")
            .GetProperty("schema");
        var required = scriptSchema
            .GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("youtube_description", required);
        Assert.Contains("youtube_hashtags", required);
        Assert.True(
            systemPrompt.IndexOf(
                "[ESTRUTURA NARRATIVA]",
                StringComparison.Ordinal) <
            systemPrompt.IndexOf(
                "[IDENTIDADE E COMPORTAMENTO DO PERSONAGEM]",
                StringComparison.Ordinal));
    }

    [Fact]
    public async Task OpenAiSchemaRequiresConfiguredSceneCountAndDuration()
    {
        var handler = new OpenAiResponseHandler(sceneCount: 3);
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.openai.com/v1/")
        };
        var service = new OpenAiTextGenerationService(
            client,
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions
                {
                    Provider = "OpenAI",
                    Model = "test-model",
                    ApiKey = "test-only"
                }
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));

        var scenes = await service.GenerateScenesAsync(
            new SceneGenerationRequest
            {
                OriginalQuestion = "Como funciona?",
                Script = "Um roteiro suficientemente longo para ser dividido em três cenas.",
                DesiredDurationSeconds = 18,
                TargetSceneCount = 3,
                MinSceneDurationSeconds = 5,
                MaxSceneDurationSeconds = 8
            },
            CancellationToken.None);

        Assert.Equal(3, scenes.Count);
        Assert.Equal(18, scenes.Sum(scene => scene.SuggestedVideoDurationSeconds));
        Assert.All(
            scenes,
            scene => Assert.InRange(scene.SuggestedVideoDurationSeconds, 5, 8));

        using var body = JsonDocument.Parse(handler.RequestBody!);
        var scenesSchema = body.RootElement
            .GetProperty("text")
            .GetProperty("format")
            .GetProperty("schema")
            .GetProperty("properties")
            .GetProperty("scenes");
        Assert.Equal(3, scenesSchema.GetProperty("minItems").GetInt32());
        Assert.Equal(3, scenesSchema.GetProperty("maxItems").GetInt32());

        var durationSchema = scenesSchema
            .GetProperty("items")
            .GetProperty("properties")
            .GetProperty("suggested_video_duration_seconds");
        Assert.Equal(5, durationSchema.GetProperty("minimum").GetInt32());
        Assert.Equal(8, durationSchema.GetProperty("maximum").GetInt32());
        var visualTypes = scenesSchema
            .GetProperty("items")
            .GetProperty("properties")
            .GetProperty("visual_type")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("stock_video", visualTypes);
        Assert.DoesNotContain("ai_image", visualTypes);
        Assert.DoesNotContain("ai_video", visualTypes);
    }

    [Fact]
    public async Task LongFormPromptUsesNaturalLengthAndSolOverride()
    {
        var handler = new ScriptResponseHandler();
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.openai.com/v1/")
        };
        var service = new OpenAiTextGenerationService(
            client,
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions
                {
                    Provider = "OpenAI",
                    Model = "economical-model",
                    ApiKey = "test-only"
                }
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));

        await service.GenerateScriptAsync(
            new ScriptGenerationRequest
            {
                OriginalQuestion = "Como as cidades evoluem?",
                Model = "gpt-5.6-sol",
                UseNaturalLength = true
            },
            CancellationToken.None);

        using var body = JsonDocument.Parse(handler.RequestBody!);
        Assert.Equal(
            "gpt-5.6-sol",
            body.RootElement.GetProperty("model").GetString());
        var input = body.RootElement.GetProperty("input");
        var systemPrompt = input[0].GetProperty("content").GetString()!;
        var userPrompt = input[1].GetProperty("content").GetString()!;
        Assert.Contains(
            "Não existe duração nem quantidade de palavras predefinida",
            userPrompt);
        Assert.Contains(
            "A extensão da resposta determinará a duração do vídeo",
            userPrompt);
        Assert.DoesNotContain("Duração desejada:", userPrompt);
        Assert.DoesNotContain("Quantidade aproximada:", userPrompt);
        Assert.DoesNotContain(
            "Respeite aproximadamente a duração",
            systemPrompt);
    }

    [Fact]
    public async Task LongFormScenePromptPrioritizesStockMedia()
    {
        var handler = new OpenAiResponseHandler(sceneCount: 3);
        using var client = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.openai.com/v1/")
        };
        var service = new OpenAiTextGenerationService(
            client,
            Options.Create(new AiProviderOptions
            {
                Text = new TextProviderOptions
                {
                    Provider = "OpenAI",
                    Model = "test-model",
                    ApiKey = "test-only"
                }
            }),
            Options.Create(new WorkerOptions { MaxAttempts = 1 }));

        await service.GenerateScenesAsync(
            new SceneGenerationRequest
            {
                OriginalQuestion = "Como funciona?",
                Script = "Um roteiro suficientemente longo para ser dividido em três cenas.",
                DesiredDurationSeconds = 30,
                TargetSceneCount = 3,
                MinSceneDurationSeconds = 8,
                MaxSceneDurationSeconds = 12,
                PreferStockMedia = true,
                StockMediaTargetPercent = 75,
                ReplaceStaticImagesWithAiVideo = true,
                MaxAiVideoScenes = 2
            },
            CancellationToken.None);

        using var body = JsonDocument.Parse(handler.RequestBody!);
        var systemPrompt = body.RootElement
            .GetProperty("input")[0]
            .GetProperty("content")
            .GetString()!;
        Assert.Contains(
            "stock_video em aproximadamente 75% das cenas",
            systemPrompt);
        Assert.Contains("Reserve ai_video, diagram ou title", systemPrompt);
        Assert.Contains("Não use ai_image", systemPrompt);
        Assert.Contains(
            "fotografia ou ilustração que ficaria estática",
            systemPrompt);
        Assert.Contains("ai_video em no máximo 2 cenas", systemPrompt);
        var visualTypes = body.RootElement
            .GetProperty("text")
            .GetProperty("format")
            .GetProperty("schema")
            .GetProperty("properties")
            .GetProperty("scenes")
            .GetProperty("items")
            .GetProperty("properties")
            .GetProperty("visual_type")
            .GetProperty("enum")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToArray();
        Assert.Contains("stock_video", visualTypes);
        Assert.Contains("ai_video", visualTypes);
        Assert.DoesNotContain("ai_image", visualTypes);
    }

    [Fact]
    public async Task RejectsDurationOutsideConfiguredSceneCapacity()
    {
        var request = new SceneGenerationRequest
        {
            DesiredDurationSeconds = 49,
            TargetSceneCount = 10,
            MinSceneDurationSeconds = 5,
            MaxSceneDurationSeconds = 8
        };
        var service = new FakeTextGenerationService(
            Options.Create(new AiProviderOptions
            {
                Fake = new FakeProviderOptions { DelayMilliseconds = 0 }
            }));

        var error = await Assert.ThrowsAsync<ProviderException>(
            () => service.GenerateScenesAsync(request, CancellationToken.None));

        Assert.Contains("entre 50 e 80 segundos", error.Message);
    }

    private sealed class OpenAiResponseHandler(int sceneCount) : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestBody = await request.Content!.ReadAsStringAsync(cancellationToken);
            var scenes = Enumerable.Range(1, sceneCount)
                .Select(index => new Dictionary<string, object>
                {
                    ["order"] = index,
                    ["narration"] = $"Narração {index}.",
                    ["visual_type"] = "stock_video",
                    ["visual_prompt"] = $"Educational visual {index}, no text.",
                    ["caption"] = $"Cena {index}",
                    ["suggested_video_duration_seconds"] = 6
                })
                .ToArray();
            var outputText = JsonSerializer.Serialize(new { scenes });
            var responseBody = JsonSerializer.Serialize(new
            {
                output = new[]
                {
                    new
                    {
                        type = "message",
                        content = new[]
                        {
                            new { type = "output_text", text = outputText }
                        }
                    }
                }
            });

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    responseBody,
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }

    private sealed class ScriptResponseHandler : HttpMessageHandler
    {
        public string? RequestBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestBody = await request.Content!
                .ReadAsStringAsync(cancellationToken);
            var outputText = JsonSerializer.Serialize(new
            {
                title = "Título",
                hook = "Gancho",
                full_narration = "Narração completa.",
                conclusion = "Conclusão.",
                youtube_description = "Uma descrição curta e útil.",
                youtube_hashtags = new[]
                {
                    "#InaêResponde",
                    "#Educação",
                    "#Ciência"
                }
            });
            var responseBody = JsonSerializer.Serialize(new
            {
                output = new[]
                {
                    new
                    {
                        type = "message",
                        content = new[]
                        {
                            new { type = "output_text", text = outputText }
                        }
                    }
                }
            });
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    responseBody,
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}

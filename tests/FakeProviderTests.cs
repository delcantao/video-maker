using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Providers.Images;

namespace VideoMaker.Tests;

public sealed class FakeProviderTests
{
    [Fact]
    public async Task FakeTextIsDeterministicAndCreatesAtLeastThreeScenes()
    {
        var options = Options.Create(FakeOptions());
        var service = new FakeTextGenerationService(options);
        var request = new ScriptGenerationRequest
        {
            OriginalQuestion = "Como a fotossíntese funciona?"
        };

        var first = await service.GenerateScriptAsync(request, CancellationToken.None);
        var second = await service.GenerateScriptAsync(request, CancellationToken.None);
        var scenes = await service.GenerateScenesAsync(
            new SceneGenerationRequest
            {
                OriginalQuestion = request.OriginalQuestion,
                Script = first.FullNarration
            },
            CancellationToken.None);

        Assert.Equal(first.FullNarration, second.FullNarration);
        Assert.True(scenes.Count >= 3);
        Assert.All(scenes, scene =>
        {
            Assert.True(scene.SuggestedVideoDurationSeconds is 4 or 6 or 8);
            Assert.Contains("no text", scene.VisualPrompt, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task FakeAudioAndVideoAreValidMediaFiles()
    {
        using var environment = new TestEnvironment();
        var audioService = new FakeTextToSpeechService(
            environment.Storage,
            environment.AiOptions);
        var videoService = new FakeVideoGenerationService(
            environment.Storage,
            environment.AiOptions,
            environment.FfmpegOptions,
            NullLogger<FakeVideoGenerationService>.Instance);
        var projectId = Guid.NewGuid();
        var sceneId = Guid.NewGuid();

        var audio = await audioService.GenerateAsync(
            new SpeechGenerationRequest
            {
                ProjectId = projectId,
                SceneId = sceneId,
                Text = "Este áudio de teste precisa ser válido e reproduzível."
            },
            CancellationToken.None);
        var video = await videoService.GenerateAsync(
            new VideoGenerationRequest
            {
                ProjectId = projectId,
                SceneId = sceneId,
                Prompt = "Educational test visual, no text.",
                DurationSeconds = 3
            },
            CancellationToken.None);

        var waveHeader = await ReadPrefixAsync(
            environment.Storage.GetAbsolutePath(audio.AudioFilePath),
            12);
        var videoHeader = await ReadPrefixAsync(
            environment.Storage.GetAbsolutePath(video.VideoFilePath),
            12);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(waveHeader, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(waveHeader, 8, 4));
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(videoHeader, 4, 4));
        Assert.NotEmpty(audio.Alignment);
        Assert.True(File.Exists(
            environment.Storage.GetAbsolutePath(audio.AlignmentFilePath!)));
    }

    [Fact]
    public async Task FakePipelineReachesCompletedState()
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var project = new VideoProject
        {
            OriginalQuestion = "Por que o céu parece azul?",
            Title = "Céu azul"
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var pipeline = new ProjectPipeline(
            db,
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(environment.Storage, environment.AiOptions),
            new FakeImageGenerationService(environment.Storage, environment.AiOptions),
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            new NullStockMediaService(),
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                NullLogger<FfmpegVideoRenderer>.Instance),
            environment.Storage,
            environment.AiOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.GenerateDraft
            },
            CancellationToken.None);
        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.Render
            },
            CancellationToken.None);

        db.ChangeTracker.Clear();
        var completed = await db.Projects
            .Include(x => x.Script)
            .Include(x => x.Scenes)
                .ThenInclude(x => x.Assets)
            .SingleAsync(x => x.Id == project.Id, CancellationToken.None);
        Assert.Equal(ProjectStatus.Completed, completed.Status);
        Assert.Equal(100, completed.ProgressPercent);
        Assert.NotNull(completed.Script);
        Assert.True(completed.Scenes.Count >= 3);
        Assert.All(completed.Scenes, scene =>
        {
            Assert.NotNull(scene.AudioDurationSeconds);
            Assert.Contains(scene.Assets, asset => asset.Type == AssetType.Audio);
            Assert.Contains(scene.Assets, asset => asset.Type == AssetType.Subtitle);
            Assert.Contains(
                scene.Assets,
                asset => asset.Type is AssetType.Image or AssetType.Video);
        });
        Assert.False(string.IsNullOrWhiteSpace(completed.FinalVideoPath));
        var finalPath = environment.Storage.GetAbsolutePath(completed.FinalVideoPath);
        var finalHeader = await ReadPrefixAsync(finalPath, 12);
        Assert.Equal("ftyp", System.Text.Encoding.ASCII.GetString(finalHeader, 4, 4));
    }

    private static AiProviderOptions FakeOptions() => new()
    {
        Text = new TextProviderOptions { Provider = "Fake" },
        Speech = new SpeechProviderOptions { Provider = "Fake" },
        Video = new VideoProviderOptions { Provider = "Fake" },
        Image = new ImageProviderOptions { Provider = "Fake" },
        Fake = new FakeProviderOptions { DelayMilliseconds = 0 }
    };

    private static async Task<byte[]> ReadPrefixAsync(string path, int count)
    {
        var buffer = new byte[count];
        await using var stream = File.OpenRead(path);
        var read = await stream.ReadAsync(buffer, CancellationToken.None);
        Assert.Equal(count, read);
        return buffer;
    }

    private sealed class TestEnvironment : IDisposable
    {
        private readonly string _rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));

        public TestEnvironment()
        {
            AiOptions = Options.Create(FakeOptions());
            FfmpegOptions = Options.Create(new FfmpegOptions
            {
                ExecutablePath = "ffmpeg",
                Width = 640,
                Height = 360
            });
            Storage = new LocalFileStorage(
                Options.Create(new AssetStorageOptions { RootPath = _rootPath }));
        }

        public IOptions<AiProviderOptions> AiOptions { get; }
        public IOptions<FfmpegOptions> FfmpegOptions { get; }
        public LocalFileStorage Storage { get; }

        public void Dispose()
        {
            if (Directory.Exists(_rootPath))
            {
                Directory.Delete(_rootPath, recursive: true);
            }
        }
    }

    private sealed class NullStockMediaService : IStockMediaService
    {
        public Task<StockMediaAsset?> FindMediaAsync(
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StockMediaAsset?>(null);
    }
}

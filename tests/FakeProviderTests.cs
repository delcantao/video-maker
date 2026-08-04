using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using VideoMaker.Domain;
using VideoMaker.Infrastructure;
using VideoMaker.Infrastructure.Data;
using VideoMaker.Infrastructure.DB;
using VideoMaker.Infrastructure.Providers.Images;

namespace VideoMaker.Tests;

public sealed class FakeProviderTests
{
    [Fact]
    public async Task FakeTextIsDeterministicAndCreatesConfiguredScenes()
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
                Script = first.FullNarration,
                DesiredDurationSeconds = 60,
                TargetSceneCount = 10,
                MinSceneDurationSeconds = 5,
                MaxSceneDurationSeconds = 8
            },
            CancellationToken.None);

        Assert.Equal(first.FullNarration, second.FullNarration);
        Assert.False(string.IsNullOrWhiteSpace(
            first.YouTubeDescription));
        Assert.Contains("#InaêResponde", first.YouTubeHashtags);
        Assert.Equal(10, scenes.Count);
        Assert.Equal(60, scenes.Sum(scene => scene.SuggestedVideoDurationSeconds));
        Assert.All(scenes, scene =>
        {
            Assert.InRange(scene.SuggestedVideoDurationSeconds, 5, 8);
            Assert.Contains("no text", scene.VisualPrompt, StringComparison.OrdinalIgnoreCase);
        });
        Assert.DoesNotContain(
            scenes,
            scene => scene.VisualType == "ai_video");
        Assert.DoesNotContain(
            scenes,
            scene => scene.VisualType == "ai_image");
        Assert.Contains(
            scenes,
            scene => scene.VisualType == "stock_video");
    }

    [Fact]
    public async Task FakeLongFormScenesFollowStockMediaTarget()
    {
        var service = new FakeTextGenerationService(
            Options.Create(FakeOptions()));
        var script = await service.GenerateScriptAsync(
            new ScriptGenerationRequest
            {
                OriginalQuestion = "Como as florestas regulam o clima?",
                UseNaturalLength = true
            },
            CancellationToken.None);

        var scenes = await service.GenerateScenesAsync(
            new SceneGenerationRequest
            {
                OriginalQuestion = "Como as florestas regulam o clima?",
                Script = script.FullNarration,
                DesiredDurationSeconds = 80,
                TargetSceneCount = 8,
                MinSceneDurationSeconds = 8,
                MaxSceneDurationSeconds = 12,
                PreferStockMedia = true,
                StockMediaTargetPercent = 75,
                ReplaceStaticImagesWithAiVideo = true,
                MaxAiVideoScenes = 2
            },
            CancellationToken.None);

        Assert.Equal(6, scenes.Count(scene => scene.VisualType == "stock_video"));
        Assert.Equal(2, scenes.Count(scene => scene.VisualType == "ai_video"));
        Assert.DoesNotContain(
            scenes,
            scene => scene.VisualType == "ai_image");
    }

    [Fact]
    public async Task PipelineCapsNonCompliantAiVideoPlanAndUsesStockVideo()
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var project = new VideoProject
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Inaê",
            CharacterSystemPrompt = "Narre de forma clara.",
            VoiceProvider = "Fake",
            OriginalQuestion = "Como os satélites se comunicam?",
            Title = "Comunicação por satélite",
            DesiredDurationSeconds = 30,
            TargetSceneCount = 6,
            MinSceneDurationSeconds = 3,
            MaxSceneDurationSeconds = 6,
            Script = new Script
            {
                Title = "Comunicação por satélite",
                FullText =
                    "Satélites recebem sinais enviados por antenas terrestres. " +
                    "Eles processam as frequências e retransmitem os dados para " +
                    "outras regiões. A órbita, a potência e a latência afetam " +
                    "a qualidade final da comunicação."
            }
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new AllAiVideoTextGenerationService(),
            new FakeTextToSpeechService(
                environment.Storage,
                environment.AiOptions),
            new FakeImageGenerationService(
                environment.Storage,
                environment.AiOptions),
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            new NullStockMediaService(),
            new NullStockMediaImageAnimator(),
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(
                    environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            Options.Create(new AiVideoGenerationOptions
            {
                Enabled = true,
                Provider = "Fake",
                MaxVideosPerProject = 2
            }),
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.GenerateScenes,
                Attempts = 1
            },
            CancellationToken.None);

        Assert.Equal(
            2,
            project.Scenes.Count(
                scene => scene.VisualType == VisualType.AiVideo));
        Assert.Equal(
            4,
            project.Scenes.Count(
                scene => scene.VisualType == VisualType.StockVideo));
        Assert.DoesNotContain(
            project.Scenes,
            scene => scene.VisualType == VisualType.AiImage);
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
    public async Task RendererIgnoresSubtitleAssetWhenOverlayIsDisabled()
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
        var project = new VideoProject
        {
            OriginalQuestion = "Como a luz viaja?",
            Title = "A viagem da luz",
            BurnSubtitles = false,
            OutputWidth = 640,
            OutputHeight = 360
        };
        var scene = new Scene
        {
            ProjectId = project.Id,
            Order = 1,
            Narration = "A luz viaja muito rápido.",
            DurationSeconds = 8,
            Status = SceneStatus.VisualReady
        };
        var audio = await audioService.GenerateAsync(
            new SpeechGenerationRequest
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Text = scene.Narration,
                TargetDurationSeconds = 8
            },
            CancellationToken.None);
        var video = await videoService.GenerateAsync(
            new VideoGenerationRequest
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Prompt = "Educational light beam, no text.",
                DurationSeconds = 8
            },
            CancellationToken.None);
        scene.AudioDurationSeconds = audio.DurationSeconds;
        scene.VideoDurationSeconds = video.DurationSeconds;
        scene.Assets.AddRange(
        [
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Audio,
                FilePath = audio.AudioFilePath
            },
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Video,
                FilePath = video.VideoFilePath
            },
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Subtitle,
                FilePath = "arquivo-que-nao-existe.srt"
            }
        ]);
        var renderer = new FfmpegVideoRenderer(
            environment.Storage,
            environment.FfmpegOptions,
            environment.ThumbnailOptions,
            new BackgroundMusicPlaylistSelector(),
            NullLogger<FfmpegVideoRenderer>.Instance);

        var output = await renderer.RenderAsync(
            project,
            [scene],
            CancellationToken.None);

        Assert.True(File.Exists(environment.Storage.GetAbsolutePath(output)));
    }

    [Fact]
    public async Task RendererPrependsTwoSecondBrandedIntroToShorts()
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
        var project = new VideoProject
        {
            OriginalQuestion = "Como a luz viaja?",
            Title = "A viagem da luz",
            Kind = ProjectKind.YouTubeShort,
            BurnSubtitles = false,
            OutputWidth = 360,
            OutputHeight = 640
        };
        var scene = new Scene
        {
            ProjectId = project.Id,
            Order = 1,
            Narration = "A luz viaja muito rápido.",
            DurationSeconds = 3,
            Status = SceneStatus.VisualReady
        };
        var audio = await audioService.GenerateAsync(
            new SpeechGenerationRequest
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Text = scene.Narration,
                TargetDurationSeconds = 3
            },
            CancellationToken.None);
        var video = await videoService.GenerateAsync(
            new VideoGenerationRequest
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Prompt = "Educational light beam, no text.",
                DurationSeconds = 3
            },
            CancellationToken.None);
        scene.AudioDurationSeconds = audio.DurationSeconds;
        scene.VideoDurationSeconds = video.DurationSeconds;
        scene.Assets.AddRange(
        [
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Audio,
                FilePath = audio.AudioFilePath
            },
            new Asset
            {
                SceneId = scene.Id,
                Type = AssetType.Video,
                FilePath = video.VideoFilePath
            }
        ]);
        var renderer = new FfmpegVideoRenderer(
            environment.Storage,
            environment.FfmpegOptions,
            environment.ThumbnailOptions,
            new BackgroundMusicPlaylistSelector(),
            NullLogger<FfmpegVideoRenderer>.Instance);

        var output = await renderer.RenderAsync(
            project,
            [scene],
            CancellationToken.None);
        var outputPath = environment.Storage.GetAbsolutePath(output);
        var outputDuration = await ProbeDurationAsync(outputPath);

        Assert.True(File.Exists(outputPath));
        Assert.InRange(
            outputDuration,
            audio.DurationSeconds + 1.8,
            audio.DurationSeconds + 2.3);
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
        db.Characters.Add(new Character
        {
            Id = DefaultCharacters.InaeId,
            Name = "Inaê",
            Description = "Narradora de teste.",
            SystemPrompt = "Narre a partir de uma perspectiva brasileira.",
            VoiceProvider = "Fake",
            IsDefault = true,
            IsActive = true
        });
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(environment.Storage, environment.AiOptions),
            new FakeImageGenerationService(environment.Storage, environment.AiOptions),
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            new NullStockMediaService(),
            new NullStockMediaImageAnimator(),
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            environment.AiVideoOptions,
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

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
        Assert.Equal(
            environment.SceneGenerationOptions.Value.TargetSceneCount,
            completed.Scenes.Count);
        Assert.Equal(60, completed.Scenes.Sum(scene => scene.DurationSeconds));
        Assert.All(completed.Scenes, scene =>
        {
            Assert.Equal(2, scene.AttemptCount);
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
        Assert.False(string.IsNullOrWhiteSpace(completed.ThumbnailPath));
        Assert.False(string.IsNullOrWhiteSpace(completed.ThumbnailQuestion));
        var thumbnailPath = environment.Storage.GetAbsolutePath(
            completed.ThumbnailPath);
        using var thumbnail =
            await SixLabors.ImageSharp.Image.LoadAsync(thumbnailPath);
        Assert.Equal(1280, thumbnail.Width);
        Assert.Equal(720, thumbnail.Height);
    }

    [Fact]
    public async Task DraftRetryPreservesCompletedPaidStages()
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var project = new VideoProject
        {
            OriginalQuestion = "Como as marÃ©s se formam?",
            Title = "FormaÃ§Ã£o das marÃ©s"
        };
        db.Characters.Add(new Character
        {
            Id = DefaultCharacters.InaeId,
            Name = "InaÃª",
            Description = "Narradora de teste.",
            SystemPrompt = "Narre de forma clara.",
            VoiceProvider = "Fake",
            IsDefault = true,
            IsActive = true
        });
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var aiVideoOptions = Options.Create(new AiVideoGenerationOptions
        {
            Enabled = true,
            Provider = "Fake",
            MaxVideosPerProject = 12
        });
        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(
                environment.Storage,
                environment.AiOptions),
            new FakeImageGenerationService(
                environment.Storage,
                environment.AiOptions),
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            new NullStockMediaService(),
            new NullStockMediaImageAnimator(),
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(
                    environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            aiVideoOptions,
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.GenerateDraft,
                Attempts = 1
            },
            CancellationToken.None);

        var scriptId = project.Script!.Id;
        var sceneIds = project.Scenes
            .OrderBy(scene => scene.Order)
            .Select(scene => scene.Id)
            .ToArray();
        Assert.All(project.Scenes, scene => Assert.Equal(2, scene.AttemptCount));

        var missingScene = project.Scenes.OrderBy(scene => scene.Order).Last();
        var missingVisual = missingScene.Assets.Single(
            asset => asset.Type is AssetType.Image or AssetType.Video);
        environment.Storage.Delete(missingVisual.FilePath);
        db.Assets.Remove(missingVisual);
        missingScene.Assets.Remove(missingVisual);
        missingScene.Status = SceneStatus.AudioReady;

        var thumbnailPath = environment.Storage.GetAbsolutePath(
            project.ThumbnailPath!);
        var preservedThumbnailTimestamp =
            new DateTime(2001, 2, 3, 4, 5, 6, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(
            thumbnailPath,
            preservedThumbnailTimestamp);
        await db.SaveChangesAsync(CancellationToken.None);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                Type = JobType.GenerateDraft,
                Attempts = 2
            },
            CancellationToken.None);

        db.ChangeTracker.Clear();
        var resumed = await db.Projects
            .Include(value => value.Script)
            .Include(value => value.Scenes)
                .ThenInclude(scene => scene.Assets)
            .SingleAsync(
                value => value.Id == project.Id,
                CancellationToken.None);
        Assert.Equal(scriptId, resumed.Script!.Id);
        Assert.Equal(
            sceneIds,
            resumed.Scenes
                .OrderBy(scene => scene.Order)
                .Select(scene => scene.Id)
                .ToArray());
        Assert.All(
            resumed.Scenes.Where(scene => scene.Id != missingScene.Id),
            scene => Assert.Equal(2, scene.AttemptCount));
        Assert.Equal(
            3,
            resumed.Scenes.Single(scene => scene.Id == missingScene.Id)
                .AttemptCount);
        Assert.All(
            resumed.Scenes,
            scene =>
            {
                Assert.Contains(
                    scene.Assets,
                    asset => asset.Type == AssetType.Audio);
                Assert.Contains(
                    scene.Assets,
                    asset => asset.Type == AssetType.Subtitle);
                Assert.Contains(
                    scene.Assets,
                    asset => asset.Type is AssetType.Image or AssetType.Video);
            });
        Assert.Equal(
            preservedThumbnailTimestamp,
            File.GetLastWriteTimeUtc(thumbnailPath));
    }

    [Theory]
    [InlineData(VisualType.StockVideo)]
    [InlineData(VisualType.AiImage)]
    public async Task StockImagesAreAnimatedAndSourceIsExcludedLater(
        VisualType visualType)
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var oldSource = StockImage("old-source");
        var scene = new Scene
        {
            Order = 1,
            Narration = "Narração de teste.",
            DurationSeconds = 6,
            AudioDurationSeconds = 6,
            VisualType = visualType,
            Prompt = "river seen from above",
            Status = SceneStatus.VisualReady
        };
        scene.Assets.Add(new Asset
        {
            SceneId = scene.Id,
            Type = AssetType.Video,
            FilePath = "old-visual.mp4",
            Provider = "ViduQ2",
            Model = "viduq2-turbo",
            ExternalJobId = "old-vidu-task",
            SourceMetadataJson = JsonSerializer.Serialize(
                oldSource,
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
                })
        });
        var project = new VideoProject
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Inaê",
            CharacterSystemPrompt = "Narre de forma clara.",
            VoiceProvider = "Fake",
            OriginalQuestion = "Como os rios se formam?",
            Title = "Formação dos rios",
            VideoModel = "stock-video",
            Scenes = [scene]
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var newSource = StockImage("new-source");
        var stockMedia = new CapturingStockMediaService(newSource);
        var imageGeneration =
            new CapturingStockMediaImageGenerationService(newSource);
        var animator = new CapturingStockMediaImageAnimator();
        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(
                environment.Storage,
                environment.AiOptions),
            imageGeneration,
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            stockMedia,
            animator,
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(
                    environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            environment.AiVideoOptions,
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Type = JobType.RegenerateSceneVisual
            },
            CancellationToken.None);

        db.ChangeTracker.Clear();
        var savedScene = await db.Scenes
            .Include(item => item.Assets)
            .SingleAsync(
                item => item.Id == scene.Id,
                CancellationToken.None);
        var visual = Assert.Single(savedScene.Assets);
        Assert.Equal(AssetType.Video, visual.Type);
        Assert.Equal("ViduQ2", visual.Provider);
        Assert.Equal("vidu-new-task", visual.ExternalJobId);
        Assert.Contains("\"provider\":\"Pexels\"", visual.SourceMetadataJson);
        Assert.Equal(VisualType.StockVideo, savedScene.VisualType);
        Assert.NotNull(animator.Request);
        Assert.Equal(newSource.LocalPath, animator.Request.FirstFrameImagePath);
        Assert.Contains(
            stockMedia.Request!.ExcludedAssets,
            item =>
                item.Provider == "Pexels" &&
                item.ProviderAssetId == "old-source");
    }

    [Fact]
    public async Task StockImageFallbackDoesNotExceedAiVideoProjectLimit()
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var reservedScenes = Enumerable.Range(1, 2)
            .Select(index => new Scene
            {
                Order = index,
                Narration = $"Narração reservada {index}.",
                DurationSeconds = 6,
                VisualType = VisualType.AiVideo,
                Prompt = $"abstract concept {index}",
                Status = SceneStatus.AudioReady
            })
            .ToArray();
        var stockScene = new Scene
        {
            Order = 3,
            Narration = "Narração da mídia pública.",
            DurationSeconds = 6,
            AudioDurationSeconds = 6,
            VisualType = VisualType.StockVideo,
            Prompt = "public satellite antenna footage",
            Status = SceneStatus.AudioReady
        };
        var project = new VideoProject
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Inaê",
            CharacterSystemPrompt = "Narre de forma clara.",
            VoiceProvider = "Fake",
            OriginalQuestion = "Como satélites trocam dados?",
            Title = "Comunicação por satélite",
            Scenes = [.. reservedScenes, stockScene]
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var source = StockImage("stock-fallback");
        var stockMedia = new CapturingStockMediaService(source);
        var animator = new CapturingStockMediaImageAnimator();
        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(
                environment.Storage,
                environment.AiOptions),
            new FakeImageGenerationService(
                environment.Storage,
                environment.AiOptions),
            new FakeVideoGenerationService(
                environment.Storage,
                environment.AiOptions,
                environment.FfmpegOptions,
                NullLogger<FakeVideoGenerationService>.Instance),
            stockMedia,
            animator,
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(
                    environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            Options.Create(new AiVideoGenerationOptions
            {
                Enabled = true,
                Provider = "ViduQ2",
                MaxVideosPerProject = 2
            }),
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                SceneId = stockScene.Id,
                Type = JobType.RegenerateSceneVisual
            },
            CancellationToken.None);

        Assert.Null(animator.Request);
        var asset = Assert.Single(stockScene.Assets);
        Assert.Equal(AssetType.Image, asset.Type);
        Assert.Equal("Pexels", asset.Provider);
    }

    [Fact]
    public async Task AiVideoUsesGeneratedImageAsFirstFrameWithScenePrompt()
    {
        using var environment = new TestEnvironment();
        var databaseOptions = new DbContextOptionsBuilder<VideoMakerDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString("N"))
            .Options;
        await using var db = new VideoMakerDbContext(databaseOptions);
        var scene = new Scene
        {
            Order = 1,
            Narration = "A floresta troca umidade com a atmosfera.",
            DurationSeconds = 8,
            VisualType = VisualType.AiVideo,
            Prompt =
                "Aerial rainforest canopy releasing mist, slow cinematic push in.",
            Status = SceneStatus.ScriptReady
        };
        var project = new VideoProject
        {
            CharacterId = Guid.NewGuid(),
            CharacterName = "Inaê",
            CharacterSystemPrompt = "Narre de forma clara.",
            VoiceProvider = "Fake",
            OriginalQuestion = "Como a floresta influencia a chuva?",
            Title = "Floresta e chuva",
            Scenes = [scene]
        };
        db.Projects.Add(project);
        await db.SaveChangesAsync(CancellationToken.None);

        var seedSource = StockImage("seed-source");
        var imageGeneration =
            new CapturingStockMediaImageGenerationService(seedSource);
        var aiVideo = new CapturingAiVideoGenerationService();
        var pipeline = new ProjectPipeline(
            db,
            new CharacterService(db, environment.AiOptions),
            new FakeTextGenerationService(environment.AiOptions),
            new FakeTextToSpeechService(
                environment.Storage,
                environment.AiOptions),
            imageGeneration,
            aiVideo,
            new NullStockMediaService(),
            new NullStockMediaImageAnimator(),
            new FfmpegVideoRenderer(
                environment.Storage,
                environment.FfmpegOptions,
                environment.ThumbnailOptions,
                new BackgroundMusicPlaylistSelector(),
                NullLogger<FfmpegVideoRenderer>.Instance),
            new ThumbnailGenerationService(
                new FakeThumbnailBackgroundGenerationService(
                    environment.AiOptions),
                new ThumbnailComposer(environment.ThumbnailOptions.Value),
                environment.Storage,
                environment.ThumbnailOptions),
            new NullYouTubeService(),
            environment.Storage,
            Options.Create(new AiVideoGenerationOptions
            {
                Enabled = true,
                Provider = "ViduQ2",
                ImageToVideoModel = "viduq2-turbo",
                Resolution = "720p"
            }),
            environment.SceneGenerationOptions,
            Options.Create(new LongFormGenerationOptions()),
            environment.ThumbnailOptions);

        await pipeline.ExecuteAsync(
            new ProjectJob
            {
                ProjectId = project.Id,
                SceneId = scene.Id,
                Type = JobType.RegenerateSceneVisual
            },
            CancellationToken.None);

        Assert.NotNull(imageGeneration.Request);
        var videoRequest = Assert.IsType<VideoGenerationRequest>(
            aiVideo.Request);
        Assert.Equal(seedSource.LocalPath, videoRequest.FirstFrameImagePath);
        Assert.Equal("viduq2-turbo", videoRequest.Model);
        Assert.Equal("720p", videoRequest.Resolution);
        Assert.Contains(scene.Prompt, videoRequest.Prompt);
        Assert.Contains("supplied image as the first frame", videoRequest.Prompt);
        var asset = Assert.Single(scene.Assets);
        Assert.Equal(AssetType.Video, asset.Type);
        Assert.Equal("ViduQ2", asset.Provider);
        Assert.Contains(
            "\"providerAssetId\":\"seed-source\"",
            asset.SourceMetadataJson);
    }

    private static AiProviderOptions FakeOptions() => new()
    {
        Text = new TextProviderOptions { Provider = "Fake" },
        Speech = new SpeechProviderOptions { Provider = "Fake" },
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

    private static async Task<double> ProbeDurationAsync(string path)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffprobe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-show_entries");
        startInfo.ArgumentList.Add("format=duration");
        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("default=noprint_wrappers=1:nokey=1");
        startInfo.ArgumentList.Add(path);

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("Não foi possível iniciar o ffprobe.");
        var standardOutput = await process.StandardOutput.ReadToEndAsync();
        var standardError = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"O ffprobe falhou ao ler a duração do vídeo: {standardError}");
        }

        return double.Parse(
            standardOutput.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture);
    }

    private static StockMediaAsset StockImage(string id) => new()
    {
        Provider = "Pexels",
        ProviderAssetId = id,
        MediaType = StockMediaType.Image,
        SourceUrl = $"https://www.pexels.com/photo/{id}",
        DownloadUrl = $"https://images.pexels.com/{id}.jpg",
        LocalPath = $"projects/test/scenes/test/stock-pexels-{id}.jpg",
        SearchQuery = "river"
    };

    private sealed class TestEnvironment : IDisposable
    {
        private readonly string _rootPath = Path.Combine(
            Path.GetTempPath(),
            "videomaker-tests",
            Guid.NewGuid().ToString("N"));

        public TestEnvironment()
        {
            AiOptions = Options.Create(FakeOptions());
            AiVideoOptions = Options.Create(new AiVideoGenerationOptions
            {
                Enabled = true,
                Provider = "Fake",
                MaxVideosPerProject = 12
            });
            SceneGenerationOptions = Options.Create(new SceneGenerationOptions());
            FfmpegOptions = Options.Create(new FfmpegOptions
            {
                ExecutablePath = "ffmpeg",
                Width = 640,
                Height = 360
            });
            ThumbnailOptions = Options.Create(new ThumbnailOptions
            {
                FontPath = Path.Combine(
                    AppContext.BaseDirectory,
                    "fonts",
                    "bebas-neue",
                    "BebasNeue-Regular.ttf"),
                Background = new ThumbnailBackgroundOptions
                {
                    Provider = "Fake"
                }
            });
            Storage = new LocalFileStorage(
                Options.Create(new AssetStorageOptions { RootPath = _rootPath }));
        }

        public IOptions<AiProviderOptions> AiOptions { get; }
        public IOptions<AiVideoGenerationOptions> AiVideoOptions { get; }
        public IOptions<SceneGenerationOptions> SceneGenerationOptions { get; }
        public IOptions<FfmpegOptions> FfmpegOptions { get; }
        public IOptions<ThumbnailOptions> ThumbnailOptions { get; }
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

    private sealed class AllAiVideoTextGenerationService
        : ITextGenerationService
    {
        public Task<GeneratedScript> GenerateScriptAsync(
            ScriptGenerationRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<GeneratedScene>> GenerateScenesAsync(
            SceneGenerationRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GeneratedScene>>(
                Enumerable.Range(1, request.TargetSceneCount)
                    .Select(index => new GeneratedScene
                    {
                        Order = index,
                        Narration = $"Narração da cena {index}.",
                        VisualType = "ai_video",
                        VisualPrompt =
                            $"Satellite communication scene {index}, no text.",
                        Caption = $"Cena {index}",
                        SuggestedVideoDurationSeconds = 5
                    })
                    .ToArray());
    }

    private sealed class CapturingStockMediaService(StockMediaAsset result)
        : IStockMediaService
    {
        public StockMediaSearchRequest? Request { get; private set; }

        public Task<StockMediaAsset?> FindMediaAsync(
            StockMediaSearchRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult<StockMediaAsset?>(result);
        }
    }

    private sealed class CapturingStockMediaImageGenerationService(
        StockMediaAsset result)
        : IImageGenerationService
    {
        public ImageGenerationRequest? Request { get; private set; }

        public Task<ImageGenerationResult> GenerateAsync(
            ImageGenerationRequest request,
            CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new ImageGenerationResult
            {
                ImageFilePath = result.LocalPath!,
                Provider = result.Provider,
                Model = "stock-image",
                ExternalJobId = result.ProviderAssetId,
                SourceAsset = result
            });
        }
    }

    private sealed class CapturingStockMediaImageAnimator
        : IStockMediaImageAnimator
    {
        public VideoGenerationRequest? Request { get; private set; }

        public Task<VideoGenerationResult?> TryAnimateAsync(
            StockMediaAsset source,
            VideoGenerationRequest request,
            CancellationToken cancellationToken = default)
        {
            Request = request;
            return Task.FromResult<VideoGenerationResult?>(new()
            {
                VideoFilePath = "projects/test/scenes/test/visual.mp4",
                Provider = "ViduQ2",
                Model = "viduq2-turbo",
                ExternalJobId = "vidu-new-task",
                DurationSeconds = request.DurationSeconds,
                SourceAsset = source
            });
        }
    }

    private sealed class CapturingAiVideoGenerationService
        : IVideoGenerationService
    {
        public VideoGenerationRequest? Request { get; private set; }

        public Task<VideoGenerationResult> GenerateAsync(
            VideoGenerationRequest request,
            CancellationToken cancellationToken)
        {
            Request = request;
            return Task.FromResult(new VideoGenerationResult
            {
                VideoFilePath =
                    "projects/test/scenes/test/ai-video.mp4",
                Provider = "ViduQ2",
                Model = request.Model ?? "viduq2-turbo",
                ExternalJobId = "vidu-ai-task",
                DurationSeconds = request.DurationSeconds
            });
        }
    }

    private sealed class NullStockMediaImageAnimator
        : IStockMediaImageAnimator
    {
        public Task<VideoGenerationResult?> TryAnimateAsync(
            StockMediaAsset source,
            VideoGenerationRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<VideoGenerationResult?>(null);
    }

    private sealed class NullYouTubeService : IYouTubeService
    {
        public bool IsConfigured => false;

        public string CreateAuthorizationUrl(string state) =>
            throw new NotSupportedException();

        public Task CompleteAuthorizationAsync(
            string authorizationCode,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsConnectedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<bool> HasUploadPermissionAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<bool> HasCommentsPermissionAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult(false);

        public Task<YouTubeConnectedAccount?> GetConnectedAccountAsync(
            CancellationToken cancellationToken) =>
            Task.FromResult<YouTubeConnectedAccount?>(null);

        public Task<YouTubePublishResult> PublishAsync(
            YouTubePublishRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}

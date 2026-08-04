using Microsoft.EntityFrameworkCore;
using Pgvector;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.DB;

public sealed class VideoMakerDbContext(DbContextOptions<VideoMakerDbContext> options)
    : DbContext(options)
{
    public DbSet<Character> Characters => Set<Character>();
    public DbSet<VideoProject> Projects => Set<VideoProject>();
    public DbSet<Script> Scripts => Set<Script>();
    public DbSet<Scene> Scenes => Set<Scene>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<ProjectJob> Jobs => Set<ProjectJob>();
    public DbSet<YouTubeCredential> YouTubeCredentials => Set<YouTubeCredential>();
    public DbSet<VideoApiUsage> VideoApiUsages => Set<VideoApiUsage>();
    public DbSet<ApiPrice> ApiPrices => Set<ApiPrice>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<QuestionCluster> QuestionClusters => Set<QuestionCluster>();
    public DbSet<Embedding> Embeddings => Set<Embedding>();
    public DbSet<GeneratedVideo> GeneratedVideos => Set<GeneratedVideo>();
    public DbSet<VideoGenerationJob> VideoGenerationJobs =>
        Set<VideoGenerationJob>();
    public DbSet<Publication> Publications => Set<Publication>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<Character>(entity =>
        {
            entity.ToTable("Characters");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120);
            entity.Property(x => x.Description).HasMaxLength(2_000);
            entity.Property(x => x.SystemPrompt).HasColumnType("text");
            entity.Property(x => x.Country).HasMaxLength(100);
            entity.Property(x => x.State).HasMaxLength(100);
            entity.Property(x => x.City).HasMaxLength(100);
            entity.Property(x => x.Neighborhood).HasMaxLength(120);
            entity.Property(x => x.LanguageVariant).HasMaxLength(20);
            entity.Property(x => x.CulturalPerspective).HasMaxLength(2_000);
            entity.Property(x => x.Tone).HasMaxLength(500);
            entity.Property(x => x.RegionalismIntensity).HasMaxLength(80);
            entity.Property(x => x.VoiceProvider).HasMaxLength(80);
            entity.Property(x => x.VoiceId).HasMaxLength(200);
            entity.HasIndex(x => x.Name);
            entity.HasIndex(x => x.IsDefault)
                .IsUnique()
                .HasFilter("\"IsDefault\" = TRUE");
        });

        modelBuilder.Entity<VideoProject>(entity =>
        {
            entity.ToTable("Projects");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CharacterName).HasMaxLength(120);
            entity.Property(x => x.CharacterSystemPrompt).HasColumnType("text");
            entity.Property(x => x.VoiceProvider).HasMaxLength(80);
            entity.Property(x => x.VoiceId).HasMaxLength(200);
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.GenerationNotes).HasColumnType("text");
            entity.Property(x => x.AspectRatio).HasMaxLength(20);
            entity.Property(x => x.TextModel).HasMaxLength(160);
            entity.Property(x => x.SpeechModel).HasMaxLength(160);
            entity.Property(x => x.VideoModel).HasMaxLength(160);
            entity.Property(x => x.Title).HasMaxLength(160);
            entity.Property(x => x.OriginalQuestion).HasMaxLength(8_000);
            entity.Property(x => x.ThumbnailPath).HasMaxLength(500);
            entity.Property(x => x.ThumbnailBackgroundPath).HasMaxLength(500);
            entity.Property(x => x.ThumbnailQuestion).HasMaxLength(300);
            entity.Property(x => x.ThumbnailProvider).HasMaxLength(80);
            entity.Property(x => x.ThumbnailModel).HasMaxLength(120);
            entity.Property(x => x.InstagramThumbnailPath).HasMaxLength(500);
            entity.Property(x => x.InstagramThumbnailBackgroundPath).HasMaxLength(500);
            entity.Property(x => x.InstagramThumbnailQuestion).HasMaxLength(300);
            entity.Property(x => x.InstagramThumbnailProvider).HasMaxLength(80);
            entity.Property(x => x.InstagramThumbnailModel).HasMaxLength(120);
            entity.Property(x => x.YouTubeVideoId).HasMaxLength(32);
            entity.Property(x => x.YouTubeUrl).HasMaxLength(500);
            entity.Property(x => x.YouTubeUploadWarning).HasMaxLength(1_000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasOne(x => x.Character)
                .WithMany(x => x.Projects)
                .HasForeignKey(x => x.CharacterId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Script)
                .WithOne(x => x.Project)
                .HasForeignKey<Script>(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.Scenes)
                .WithOne(x => x.Project)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.Jobs)
                .WithOne(x => x.Project)
                .HasForeignKey(x => x.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.ApiUsages)
                .WithOne(x => x.Video)
                .HasForeignKey(x => x.VideoId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.GeneratedShort)
                .WithOne(x => x.Project)
                .HasForeignKey<GeneratedVideo>(x => x.ProjectId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Script>(entity =>
        {
            entity.ToTable("Scripts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200);
            entity.Property(x => x.Hook).HasMaxLength(2_000);
            entity.Property(x => x.Conclusion).HasMaxLength(2_000);
            entity.Property(x => x.YouTubeDescription).HasMaxLength(600);
            entity.Property(x => x.YouTubeHashtags).HasMaxLength(500);
            entity.Property(x => x.Provider).HasMaxLength(80);
            entity.Property(x => x.Model).HasMaxLength(120);
        });

        modelBuilder.Entity<Scene>(entity =>
        {
            entity.ToTable("Scenes");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.VisualType).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Narration).HasMaxLength(4_000);
            entity.Property(x => x.Prompt).HasMaxLength(4_000);
            entity.Property(x => x.Caption).HasMaxLength(500);
            entity.Property(x => x.AlignmentFilePath).HasMaxLength(500);
            entity.Property(x => x.ExternalJobId).HasMaxLength(1_000);
            entity.Property(x => x.ErrorMessage).HasMaxLength(1_000);
            entity.HasIndex(x => new { x.ProjectId, x.Order }).IsUnique();
            entity.HasMany(x => x.Assets)
                .WithOne(x => x.Scene)
                .HasForeignKey(x => x.SceneId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasMany(x => x.ApiUsages)
                .WithOne(x => x.Scene)
                .HasForeignKey(x => x.SceneId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Asset>(entity =>
        {
            entity.ToTable("Assets");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.FilePath).HasMaxLength(500);
            entity.Property(x => x.Provider).HasMaxLength(80);
            entity.Property(x => x.Model).HasMaxLength(120);
            entity.Property(x => x.ExternalJobId).HasMaxLength(1_000);
            entity.Property(x => x.SourceMetadataJson).HasColumnType("jsonb");
        });

        modelBuilder.Entity<ProjectJob>(entity =>
        {
            entity.ToTable("ProjectJobs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Error).HasMaxLength(4_000);
            entity.HasIndex(x => new { x.Status, x.AvailableAt, x.CreatedAt });
        });

        modelBuilder.Entity<YouTubeCredential>(entity =>
        {
            entity.ToTable("YouTubeCredentials");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ProtectedAccessToken).HasMaxLength(8_000);
            entity.Property(x => x.ProtectedRefreshToken).HasMaxLength(8_000);
            entity.Property(x => x.Scope).HasMaxLength(1_000);
            entity.Property(x => x.TokenType).HasMaxLength(40);
            entity.Property(x => x.ChannelId).HasMaxLength(100);
            entity.Property(x => x.ChannelTitle).HasMaxLength(200);
            entity.Property(x => x.ChannelThumbnailUrl).HasMaxLength(2_000);
            entity.HasIndex(x => x.UpdatedAt);
        });

        modelBuilder.Entity<VideoApiUsage>(entity =>
        {
            entity.ToTable("VideoApiUsages");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(80);
            entity.Property(x => x.Operation).HasMaxLength(80);
            entity.Property(x => x.Model).HasMaxLength(160);
            entity.Property(x => x.ServiceTier).HasMaxLength(80);
            entity.Property(x => x.ProviderRequestId).HasMaxLength(500);
            entity.Property(x => x.ProviderTaskId).HasMaxLength(500);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(200);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.CostStatus).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Resolution).HasMaxLength(40);
            entity.Property(x => x.RawUsageJson).HasColumnType("jsonb");
            entity.Property(x => x.ErrorCode).HasMaxLength(120);
            entity.Property(x => x.ErrorMessage).HasMaxLength(2_000);
            entity.Property(x => x.Currency).HasMaxLength(8);
            entity.Property(x => x.ReconciliationSource).HasMaxLength(500);
            entity.Property(x => x.CreditsUsed).HasPrecision(20, 8);
            entity.Property(x => x.OverageUnits).HasPrecision(20, 8);
            entity.Property(x => x.GeneratedSeconds).HasPrecision(20, 8);
            entity.Property(x => x.EstimatedCost).HasPrecision(20, 8);
            entity.Property(x => x.MarginalCost).HasPrecision(20, 8);
            entity.Property(x => x.AllocatedCost).HasPrecision(20, 8);
            entity.Property(x => x.ReconciledCost).HasPrecision(20, 8);
            entity.HasIndex(x => x.VideoId);
            entity.HasIndex(x => x.SceneId);
            entity.HasIndex(x => x.Provider);
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => new { x.Provider, x.ProviderRequestId })
                .IsUnique()
                .HasFilter("\"ProviderRequestId\" IS NOT NULL");
            entity.HasIndex(x => new { x.Provider, x.ProviderTaskId })
                .IsUnique()
                .HasFilter("\"ProviderTaskId\" IS NOT NULL");
            entity.HasIndex(x => new
            {
                x.VideoId,
                x.SceneId,
                x.Provider,
                x.Operation,
                x.Attempt
            });
            entity.HasOne(x => x.PriceVersion)
                .WithMany(x => x.Usages)
                .HasForeignKey(x => x.PriceVersionId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ApiPrice>(entity =>
        {
            entity.ToTable("ApiPrices");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(80);
            entity.Property(x => x.Model).HasMaxLength(160);
            entity.Property(x => x.Operation).HasMaxLength(80);
            entity.Property(x => x.Resolution).HasMaxLength(40);
            entity.Property(x => x.Unit).HasMaxLength(80);
            entity.Property(x => x.Currency).HasMaxLength(8);
            entity.Property(x => x.SourceUrl).HasMaxLength(1_000);
            entity.Property(x => x.Notes).HasMaxLength(2_000);
            entity.Property(x => x.InputTokenPricePerMillion).HasPrecision(20, 8);
            entity.Property(x => x.CachedInputTokenPricePerMillion).HasPrecision(20, 8);
            entity.Property(x => x.OutputTokenPricePerMillion).HasPrecision(20, 8);
            entity.Property(x => x.UnitPrice).HasPrecision(20, 8);
            entity.Property(x => x.SubscriptionPrice).HasPrecision(20, 8);
            entity.Property(x => x.IncludedUnits).HasPrecision(20, 8);
            entity.Property(x => x.OverageUnitPrice).HasPrecision(20, 8);
            entity.HasIndex(x => new
            {
                x.Provider,
                x.Model,
                x.Operation,
                x.EffectiveFrom
            });
        });

        modelBuilder.Entity<Comment>(entity =>
        {
            entity.ToTable("Comments");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.ExternalCommentId).HasMaxLength(200);
            entity.Property(x => x.VideoExternalId).HasMaxLength(100);
            entity.Property(x => x.AuthorName).HasMaxLength(300);
            entity.Property(x => x.Text).HasColumnType("text");
            entity.Property(x => x.Url).HasMaxLength(1_000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.RejectionReason).HasMaxLength(500);
            entity.HasIndex(x => new { x.Provider, x.ExternalCommentId })
                .IsUnique();
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasOne(x => x.Question)
                .WithMany(x => x.Comments)
                .HasForeignKey(x => x.QuestionId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Question>(entity =>
        {
            entity.ToTable("Questions");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.TargetKind)
                .HasConversion<string>()
                .HasMaxLength(32);
            entity.Property(x => x.Priority).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.RawInput).HasColumnType("text");
            entity.Property(x => x.Text).HasColumnType("text");
            entity.Property(x => x.NormalizedText).HasColumnType("text");
            entity.Property(x => x.ProvisionalTitle).HasMaxLength(300);
            entity.Property(x => x.Subject).HasMaxLength(300);
            entity.Property(x => x.Category).HasMaxLength(120);
            entity.Property(x => x.Approach).HasColumnType("text");
            entity.Property(x => x.Hook).HasColumnType("text");
            entity.Property(x => x.MainPointsJson).HasColumnType("jsonb");
            entity.Property(x => x.KeywordsJson).HasColumnType("jsonb");
            entity.Property(x => x.SearchTermsJson).HasColumnType("jsonb");
            entity.Property(x => x.Complexity).HasMaxLength(40);
            entity.Property(x => x.CreatedBy).HasMaxLength(300);
            entity.Property(x => x.NormalizationProvider).HasMaxLength(80);
            entity.Property(x => x.NormalizationModel).HasMaxLength(160);
            entity.Property(x => x.NormalizationEstimatedCost)
                .HasPrecision(20, 8);
            entity.Property(x => x.ProcessingError).HasMaxLength(2_000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(x => x.ClusterId);
            entity.HasIndex(x => x.IdempotencyKey)
                .IsUnique()
                .HasFilter("\"IdempotencyKey\" IS NOT NULL");
            entity.HasIndex(x => new { x.Source, x.CreatedAt });
            entity.HasIndex(x => new { x.Source, x.Status, x.CreatedAt });
            entity.HasOne(x => x.Cluster)
                .WithMany(x => x.Questions)
                .HasForeignKey(x => x.ClusterId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Character)
                .WithMany()
                .HasForeignKey(x => x.CharacterId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.DuplicateOfQuestion)
                .WithMany(x => x.Duplicates)
                .HasForeignKey(x => x.DuplicateOfQuestionId)
                .OnDelete(DeleteBehavior.SetNull);
            entity.HasOne(x => x.Embedding)
                .WithOne(x => x.Question)
                .HasForeignKey<Embedding>(x => x.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<QuestionCluster>(entity =>
        {
            entity.ToTable("QuestionClusters");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ConsolidatedQuestion).HasColumnType("text");
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.HasIndex(x => new { x.Status, x.Score });
        });

        modelBuilder.Entity<Embedding>(entity =>
        {
            entity.ToTable("Embeddings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(80);
            entity.Property(x => x.Model).HasMaxLength(160);
            if (Database.ProviderName?.Contains(
                    "InMemory",
                    StringComparison.Ordinal) == true)
            {
                entity.Property(x => x.Values)
                    .HasConversion(
                        value => VectorToString(value),
                        value => StringToVector(value));
            }
            else
            {
                entity.Property(x => x.Values).HasColumnType("vector");
            }
            entity.Property(x => x.EstimatedCost).HasPrecision(20, 8);
            entity.HasIndex(x => x.QuestionId).IsUnique();
        });

        modelBuilder.Entity<GeneratedVideo>(entity =>
        {
            entity.ToTable("GeneratedVideos");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source)
                .HasConversion<string>()
                .HasMaxLength(32);
            entity.Property(x => x.Kind)
                .HasConversion<string>()
                .HasMaxLength(32);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.TextModel).HasMaxLength(160);
            entity.Property(x => x.EmbeddingModel).HasMaxLength(160);
            entity.Property(x => x.VoiceModel).HasMaxLength(160);
            entity.Property(x => x.VideoModel).HasMaxLength(160);
            entity.Property(x => x.YouTubeVideoId).HasMaxLength(100);
            entity.Property(x => x.YouTubeUrl).HasMaxLength(1_000);
            entity.Property(x => x.EstimatedCost).HasPrecision(20, 8);
            entity.Property(x => x.Currency).HasMaxLength(8);
            entity.Property(x => x.Error).HasMaxLength(4_000);
            entity.HasIndex(x => x.ProjectId).IsUnique();
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasOne(x => x.QuestionCluster)
                .WithMany(x => x.GeneratedVideos)
                .HasForeignKey(x => x.QuestionClusterId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VideoGenerationJob>(entity =>
        {
            entity.ToTable("VideoGenerationJobs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Step).HasMaxLength(80);
            entity.Property(x => x.Error).HasMaxLength(4_000);
            entity.HasIndex(x => new { x.Status, x.AvailableAt, x.CreatedAt });
            entity.HasOne(x => x.GeneratedVideo)
                .WithMany(x => x.Jobs)
                .HasForeignKey(x => x.GeneratedVideoId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Publication>(entity =>
        {
            entity.ToTable("Publications");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Provider).HasMaxLength(40);
            entity.Property(x => x.ExternalVideoId).HasMaxLength(100);
            entity.Property(x => x.Url).HasMaxLength(1_000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(24);
            entity.Property(x => x.Error).HasMaxLength(4_000);
            entity.HasIndex(x => new { x.Provider, x.ExternalVideoId })
                .IsUnique();
            entity.HasOne(x => x.GeneratedVideo)
                .WithMany(x => x.Publications)
                .HasForeignKey(x => x.GeneratedVideoId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    private static string VectorToString(Vector vector) =>
        string.Join(
            ',',
            vector.Memory.ToArray().Select(value =>
                value.ToString(
                    "R",
                    System.Globalization.CultureInfo.InvariantCulture)));

    private static Vector StringToVector(string value) =>
        new(value.Split(
                ',',
                StringSplitOptions.RemoveEmptyEntries)
            .Select(item => float.Parse(
                item,
                System.Globalization.CultureInfo.InvariantCulture))
            .ToArray());
}

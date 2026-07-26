using Microsoft.EntityFrameworkCore;
using VideoMaker.Domain;

namespace VideoMaker.Infrastructure.DB;

public sealed class VideoMakerDbContext(DbContextOptions<VideoMakerDbContext> options)
    : DbContext(options)
{
    public DbSet<VideoProject> Projects => Set<VideoProject>();
    public DbSet<Script> Scripts => Set<Script>();
    public DbSet<Scene> Scenes => Set<Scene>();
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<ProjectJob> Jobs => Set<ProjectJob>();
    public DbSet<YouTubeCredential> YouTubeCredentials => Set<YouTubeCredential>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<VideoProject>(entity =>
        {
            entity.ToTable("Projects");
            entity.HasKey(x => x.Id);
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
        });

        modelBuilder.Entity<Script>(entity =>
        {
            entity.ToTable("Scripts");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200);
            entity.Property(x => x.Hook).HasMaxLength(2_000);
            entity.Property(x => x.Conclusion).HasMaxLength(2_000);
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
            entity.HasIndex(x => x.UpdatedAt);
        });
    }
}

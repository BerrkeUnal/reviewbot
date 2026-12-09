using Microsoft.EntityFrameworkCore;
using ReviewBot.Domain.GitHub;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class ReviewBotDbContext : DbContext
{
    public ReviewBotDbContext(DbContextOptions<ReviewBotDbContext> options)
        : base(options)
    {
    }

    public DbSet<GitHubInstallation> GitHubInstallations => Set<GitHubInstallation>();
    public DbSet<GitHubRepository> GitHubRepositories => Set<GitHubRepository>();
    public DbSet<PullRequest> PullRequests => Set<PullRequest>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<ReviewRun> ReviewRuns => Set<ReviewRun>();
    public DbSet<ReviewFile> ReviewFiles => Set<ReviewFile>();
    public DbSet<ReviewFinding> ReviewFindings => Set<ReviewFinding>();
    public DbSet<AnalysisChunk> AnalysisChunks => Set<AnalysisChunk>();

    public DbSet<PendingReviewResult> PendingReviewResults =>
    Set<PendingReviewResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<GitHubInstallation>(entity =>
        {
            entity.ToTable("github_installations");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.AccountLogin).HasMaxLength(255).IsRequired();
        });

        modelBuilder.Entity<GitHubRepository>(entity =>
        {
            entity.ToTable("github_repositories");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => x.GitHubRepositoryId).IsUnique();

            entity.Property(x => x.Owner).HasMaxLength(255).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(255).IsRequired();
            entity.Property(x => x.DefaultBranch).HasMaxLength(255).IsRequired();

            entity.HasOne<GitHubInstallation>()
                .WithMany()
                .HasForeignKey(x => x.InstallationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PullRequest>(entity =>
        {
            entity.ToTable("pull_requests");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => new { x.RepositoryId, x.Number }).IsUnique();

            entity.Property(x => x.HeadSha).HasMaxLength(64).IsRequired();
            entity.Property(x => x.BaseSha).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Author).HasMaxLength(255).IsRequired();
            entity.Property(x => x.State).HasMaxLength(32).IsRequired();

            entity.HasOne<GitHubRepository>()
                .WithMany()
                .HasForeignKey(x => x.RepositoryId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<WebhookDelivery>(entity =>
        {
            entity.ToTable("webhook_deliveries");
            entity.HasKey(x => x.DeliveryId);

            entity.Property(x => x.DeliveryId).HasMaxLength(100).IsRequired();
            entity.Property(x => x.EventName).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(100);
            entity.Property(x => x.PayloadSha256).HasMaxLength(64).IsRequired();
            entity.Property(x => x.ErrorCode).HasMaxLength(100);
        });

        modelBuilder.Entity<ReviewRun>(entity =>
        {
            entity.ToTable("review_runs");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => new { x.PullRequestId, x.HeadSha }).IsUnique();

            entity.Property(x => x.HeadSha).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Stage).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Summary).HasColumnType("longtext");
            entity.Property(x => x.Conclusion).HasColumnType("longtext");
            entity.Property(x => x.ErrorCode).HasMaxLength(100);
            entity.Property(x => x.ErrorMessage).HasColumnType("longtext");
            entity.Property(x => x.ModelId).HasMaxLength(255);
            entity.Property(x => x.PromptVersion).HasMaxLength(100);
            entity.Property(x => x.TaxonomyVersion).HasMaxLength(100);
            entity.Property(x => x.CheckRunUrl).HasMaxLength(2048);
            entity.Property(x => x.UsageMeasurementNote).HasColumnType("longtext");
            entity.Property(x => x.WarningsJson).HasColumnType("longtext");

            entity.HasIndex(x => new
            {
                x.Status,
                x.NextAttemptAtUtc,
                x.CreatedAtUtc
            })
    .HasDatabaseName("IX_review_runs_queue");

            entity.HasIndex(x => new
            {
                x.Status,
                x.LeaseExpiresAtUtc
            })
                .HasDatabaseName("IX_review_runs_expired_lease");

            entity.HasOne<PullRequest>()
                .WithMany()
                .HasForeignKey(x => x.PullRequestId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReviewFile>(entity =>
        {
            entity.ToTable("review_files");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();

            entity.Property(x => x.Path).HasMaxLength(1024).IsRequired();
            entity.Property(x => x.Language).HasMaxLength(64).IsRequired();
            entity.Property(x => x.PatchSha256).HasMaxLength(64);
            entity.Property(x => x.ChangedLinesJson).HasColumnType("longtext").IsRequired();
            entity.Property(x => x.SkipReason).HasMaxLength(255);

            entity.HasOne<ReviewRun>()
                .WithMany()
                .HasForeignKey(x => x.ReviewRunId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AnalysisChunk>(entity =>
        {
            entity.ToTable("analysis_chunks");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => new { x.ReviewFileId, x.Sequence }).IsUnique();

            entity.Property(x => x.InputSha256).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.ErrorCode).HasMaxLength(100);

            entity.HasOne<ReviewFile>()
                .WithMany()
                .HasForeignKey(x => x.ReviewFileId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ReviewFinding>(entity =>
        {
            entity.ToTable("review_findings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => x.ReviewRunId);

            entity.Property(x => x.Category).HasMaxLength(100).IsRequired();
            entity.Property(x => x.Severity).HasMaxLength(16).IsRequired();
            entity.Property(x => x.CweId).HasMaxLength(32);

            entity.Property(x => x.FilePath).HasMaxLength(1024).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(512).IsRequired();
            entity.Property(x => x.Explanation).HasColumnType("longtext").IsRequired();
            entity.Property(x => x.Recommendation).HasColumnType("longtext").IsRequired();
            entity.Property(x => x.Evidence).HasColumnType("longtext").IsRequired();

            entity.Property(x => x.FeedbackLabel).HasMaxLength(32);
            entity.Property(x => x.FeedbackReason).HasColumnType("longtext");

            entity.HasOne<ReviewRun>()
                .WithMany()
                .HasForeignKey(x => x.ReviewRunId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PendingReviewResult>(entity =>
        {
            entity.ToTable("pending_review_results");

            entity.HasKey(x => x.ReviewRunId);
            entity.Property(x => x.ReviewRunId).ValueGeneratedNever();

            entity.Property(x => x.ResultJson)
                .HasColumnType("longtext")
                .IsRequired();

            entity.Property(x => x.ResultSha256)
                .HasMaxLength(64)
                .IsRequired();

            entity.HasOne<ReviewRun>()
                .WithOne()
                .HasForeignKey<PendingReviewResult>(
                    x => x.ReviewRunId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
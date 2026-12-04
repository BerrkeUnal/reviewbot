using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Application.Reviews;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewFileStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory) : IReviewFileStore
{
    public async Task<bool> TrySaveAsync(
        Guid reviewRunId,
        Guid leaseToken,
        IReadOnlyList<PreparedReviewFile> files,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);

        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("nowUtc UTC olmalıdır.", nameof(nowUtc));

        await using var db = await dbContextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(
            IsolationLevel.ReadCommitted,
            cancellationToken);

        ReviewRun? run = null;

        // FROM SQL üzerine LINQ eklemiyoruz: FOR UPDATE sorgusu doğrudan çalışmalı.
        await foreach (var candidate in db.ReviewRuns
            .FromSqlInterpolated(
                $"SELECT * FROM review_runs WHERE Id = {reviewRunId} FOR UPDATE")
            .AsAsyncEnumerable()
            .WithCancellation(cancellationToken))
        {
            run = candidate;
            break;
        }

        if (run is null ||
            run.Status != ReviewStatus.Running ||
            run.Stage != ReviewStage.Preparing ||
            run.LeaseToken != leaseToken ||
            run.LeaseExpiresAtUtc is null ||
            run.LeaseExpiresAtUtc <= nowUtc)
        {
            return false;
        }

        var previousFiles = await db.ReviewFiles
            .Where(file => file.ReviewRunId == reviewRunId)
            .ToListAsync(cancellationToken);

        db.ReviewFiles.RemoveRange(previousFiles);

        // Retry sırasında eski dosyalar ile yenileri aynı transaction içinde değişir.
        await db.SaveChangesAsync(cancellationToken);

        foreach (var file in files)
        {
            db.ReviewFiles.Add(new ReviewFile
            {
                Id = Guid.NewGuid(),
                ReviewRunId = reviewRunId,
                Path = file.Path,
                Language = file.Language,
                PatchSha256 = file.PatchSha256,
                ChangedLinesJson = JsonSerializer.Serialize(file.ChangedLines),
                Additions = file.Additions,
                Deletions = file.Deletions,
                IsSkipped = file.IsSkipped,
                SkipReason = file.SkipReason
            });
        }

        run.Stage = ReviewStage.Analyzing;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
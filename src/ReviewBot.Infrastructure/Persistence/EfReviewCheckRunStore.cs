using System.Data;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewCheckRunStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory)
    : IReviewCheckRunStore
{
    public async Task<bool> TryAttachAsync(
        Guid reviewRunId,
        Guid leaseToken,
        long checkRunId,
        string checkRunUrl,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (reviewRunId == Guid.Empty)
            throw new ArgumentException(
                "Review run ID gerekli.", nameof(reviewRunId));

        if (leaseToken == Guid.Empty)
            throw new ArgumentException(
                "Lease token gerekli.", nameof(leaseToken));

        if (checkRunId <= 0)
            throw new ArgumentOutOfRangeException(nameof(checkRunId));

        if (!Uri.TryCreate(
                checkRunUrl,
                UriKind.Absolute,
                out var url) ||
            url.Scheme != Uri.UriSchemeHttps)
        {
            throw new ArgumentException(
                "Geçerli bir HTTPS Check Run URL gerekli.",
                nameof(checkRunUrl));
        }

        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException(
                "nowUtc UTC olmalıdır.", nameof(nowUtc));

        await using var db =
            await dbContextFactory.CreateDbContextAsync(
                cancellationToken);

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        ReviewRun? run = null;

        await foreach (var candidate in db.Set<ReviewRun>()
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
            run.LeaseToken != leaseToken ||
            run.LeaseExpiresAtUtc is null ||
            run.LeaseExpiresAtUtc <= nowUtc)
        {
            return false;
        }

        if (run.CheckRunId is not null)
        {
            // Aynı kaydın tekrar bağlanması güvenli; farklı ID ile
            // mevcut Check Run'ın üzerine yazılmaz.
            return run.CheckRunId == checkRunId &&
                   string.Equals(
                       run.CheckRunUrl,
                       checkRunUrl,
                       StringComparison.Ordinal);
        }

        run.CheckRunId = checkRunId;
        run.CheckRunUrl = checkRunUrl;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
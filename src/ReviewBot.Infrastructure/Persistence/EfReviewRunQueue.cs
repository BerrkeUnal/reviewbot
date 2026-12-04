using System.Data;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewRunQueue(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory) : IReviewRunQueue
{
    public async Task<LeasedReviewRun?> TryClaimAsync(
        DateTime nowUtc,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "nowUtc UTC olmalı.", nameof(nowUtc));
        }

        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(leaseDuration));
        }

        await using var dbContext =
    await dbContextFactory.CreateDbContextAsync(cancellationToken);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        // ToListAsync terminal işlemdir: FOR UPDATE sorgusuna
        // ek bir LINQ filtresi veya FirstOrDefaultAsync eklemiyoruz.
        var candidates = await dbContext.ReviewRuns
            .FromSqlInterpolated($"""
                SELECT *
                FROM review_runs
                WHERE (
                    Status = 'Queued'
                    AND (
                        NextAttemptAtUtc IS NULL
                        OR NextAttemptAtUtc <= {nowUtc}
                    )
                )
                OR (
                    Status = 'Running'
                    AND LeaseExpiresAtUtc IS NOT NULL
                    AND LeaseExpiresAtUtc <= {nowUtc}
                )
                OR (
                    Status = 'Failed'
                    AND Retryable = TRUE
                    AND NextAttemptAtUtc IS NOT NULL
                    AND NextAttemptAtUtc <= {nowUtc}
                )
                ORDER BY CreatedAtUtc, Id
                LIMIT 1
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

        var run = candidates.SingleOrDefault();

        if (run is null)
        {
            return null;
        }

        var wasReclaimed = run.Status == ReviewStatus.Running;
        var leaseToken = Guid.NewGuid();
        var leaseExpiresAtUtc = nowUtc.Add(leaseDuration);

        if (run.Status == ReviewStatus.Failed)
        {
            if (!ReviewStatusRules.CanTransition(
                    run.Status,
                    ReviewStatus.Queued,
                    run.Retryable))
            {
                throw new InvalidOperationException(
                    "Hatalı inceleme yeniden kuyruğa alınamıyor.");
            }

            run.Status = ReviewStatus.Queued;
        }

        run.Status = ReviewStatus.Running;
        run.ErrorCode = null;
        run.ErrorMessage = null;
        run.CompletedAtUtc = null;
        run.Stage = ReviewStage.Preparing;
        run.AttemptCount++;
        run.StartedAtUtc ??= nowUtc;
        run.LastHeartbeatAtUtc = nowUtc;
        run.LeaseToken = leaseToken;
        run.LeaseExpiresAtUtc = leaseExpiresAtUtc;
        run.NextAttemptAtUtc = null;
        run.Retryable = false;

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new LeasedReviewRun(
            run.Id,
            run.PullRequestId,
            run.HeadSha,
            leaseToken,
            leaseExpiresAtUtc,
            run.AttemptCount,
            wasReclaimed);
    }

    public async Task<bool> TryRenewLeaseAsync(
    Guid reviewRunId,
    Guid leaseToken,
    DateTime nowUtc,
    TimeSpan leaseDuration,
    CancellationToken cancellationToken)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("nowUtc UTC olmalı.", nameof(nowUtc));

        if (leaseDuration <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));

        await using var dbContext =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var matches = await dbContext.ReviewRuns
            .FromSqlInterpolated(
                $"SELECT * FROM review_runs WHERE Id = {reviewRunId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var run = matches.SingleOrDefault();

        if (run is null ||
            run.Status != ReviewStatus.Running ||
            run.LeaseToken != leaseToken ||
            run.LeaseExpiresAtUtc is null ||
            run.LeaseExpiresAtUtc <= nowUtc)
        {
            return false;
        }

        run.LastHeartbeatAtUtc = nowUtc;
        run.LeaseExpiresAtUtc = nowUtc.Add(leaseDuration);

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    public async Task<bool> TryFailAsync(
    Guid reviewRunId,
    Guid leaseToken,
    DateTime nowUtc,
    string errorCode,
    string errorMessage,
    DateTime? nextAttemptAtUtc,
    CancellationToken cancellationToken)
    {
        if (nowUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("nowUtc UTC olmalı.", nameof(nowUtc));

        if (string.IsNullOrWhiteSpace(errorCode))
            throw new ArgumentException("Hata kodu gerekli.", nameof(errorCode));

        if (nextAttemptAtUtc is { } retryAt &&
            retryAt.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "nextAttemptAtUtc UTC olmalı.",
                nameof(nextAttemptAtUtc));
        }

        await using var dbContext =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        await using var transaction =
            await dbContext.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var matches = await dbContext.ReviewRuns
            .FromSqlInterpolated(
                $"SELECT * FROM review_runs WHERE Id = {reviewRunId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var run = matches.SingleOrDefault();

        if (run is null ||
            run.Status != ReviewStatus.Running ||
            run.LeaseToken != leaseToken ||
            run.LeaseExpiresAtUtc is null ||
            run.LeaseExpiresAtUtc <= nowUtc)
        {
            return false;
        }

        run.Status = ReviewStatus.Failed;
        run.ErrorCode = errorCode;
        run.ErrorMessage = errorMessage;
        run.Retryable = nextAttemptAtUtc.HasValue;
        run.NextAttemptAtUtc = nextAttemptAtUtc;
        run.CompletedAtUtc = nextAttemptAtUtc.HasValue ? null : nowUtc;
        run.LeaseToken = null;
        run.LeaseExpiresAtUtc = null;

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }
}
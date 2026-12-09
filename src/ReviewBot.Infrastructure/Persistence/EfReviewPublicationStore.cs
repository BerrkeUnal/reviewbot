using System.Data;
using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfReviewPublicationStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory)
    : IReviewPublicationStore
{
    public async Task<bool> TryStageAsync(
        ReviewResult result,
        Guid leaseToken,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(result);
        ValidateArguments(result.ReviewId, leaseToken, nowUtc);

        _ = EfReviewResultStore.ValidateResult(result);

        var json = PendingReviewResultCodec.Serialize(result);
        var hash = PendingReviewResultCodec.Hash(json);

        await using var db =
            await dbContextFactory.CreateDbContextAsync(
                cancellationToken);

        await using var transaction =
            await db.Database.BeginTransactionAsync(
                IsolationLevel.ReadCommitted,
                cancellationToken);

        var matches = await db.ReviewRuns
            .FromSqlInterpolated(
                $"SELECT * FROM review_runs WHERE Id = {result.ReviewId} FOR UPDATE")
            .ToListAsync(cancellationToken);

        var run = matches.SingleOrDefault();

        if (!HasLease(run, leaseToken, nowUtc))
            return false;

        var existing = await db.PendingReviewResults
            .SingleOrDefaultAsync(
                x => x.ReviewRunId == result.ReviewId,
                cancellationToken);

        if (existing is not null)
        {
            if (existing.ResultSha256 != hash ||
                existing.ResultJson != json)
            {
                throw new InvalidOperationException(
                    "Bu inceleme için farklı bir sonuç zaten kaydedilmiş.");
            }
        }
        else
        {
            db.PendingReviewResults.Add(new PendingReviewResult
            {
                ReviewRunId = result.ReviewId,
                ResultJson = json,
                ResultSha256 = hash,
                CreatedAtUtc = nowUtc
            });
        }

        // Devralınan işte claim stage'i Preparing'e çeker; kayıt zaten
        // varsa da Publishing'e dönmeliyiz, yoksa TryCompleteAsync reddeder.
        run!.Stage = ReviewStage.Publishing;

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return true;
    }

    public async Task<ReviewResult?> LoadStagedAsync(
        Guid reviewRunId,
        Guid leaseToken,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        ValidateArguments(reviewRunId, leaseToken, nowUtc);

        await using var db =
            await dbContextFactory.CreateDbContextAsync(
                cancellationToken);

        var run = await db.ReviewRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.Id == reviewRunId,
                cancellationToken);

        if (!HasLease(run, leaseToken, nowUtc))
        {
            throw new InvalidOperationException(
                "Kaydedilmiş sonuç okunurken worker lease'i geçersiz.");
        }

        var pending = await db.PendingReviewResults
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.ReviewRunId == reviewRunId,
                cancellationToken);

        if (pending is null)
            return null;

        if (!string.Equals(
                pending.ResultSha256,
                PendingReviewResultCodec.Hash(pending.ResultJson),
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Kaydedilmiş sonucun SHA-256 doğrulaması başarısız.");
        }

        var result =
        PendingReviewResultCodec.Deserialize(pending.ResultJson);

        if (result is null || result.ReviewId != reviewRunId)
        {
            throw new InvalidOperationException(
                "Kaydedilmiş sonuç geçersiz.");
        }

        return result;
    }

    private static bool HasLease(
        ReviewRun? run,
        Guid leaseToken,
        DateTime nowUtc) =>
        run is not null &&
        run.Status == ReviewStatus.Running &&
        run.LeaseToken == leaseToken &&
        run.LeaseExpiresAtUtc is { } expiresAt &&
        expiresAt > nowUtc;

    private static void ValidateArguments(
        Guid reviewRunId,
        Guid leaseToken,
        DateTime nowUtc)
    {
        if (reviewRunId == Guid.Empty ||
            leaseToken == Guid.Empty ||
            nowUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException(
                "Geçerli review ID, lease token ve UTC zaman gerekli.");
        }
    }
}
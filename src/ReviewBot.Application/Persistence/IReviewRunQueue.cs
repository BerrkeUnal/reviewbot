namespace ReviewBot.Application.Persistence;

public sealed record LeasedReviewRun(
    Guid ReviewRunId,
    Guid PullRequestId,
    string HeadSha,
    Guid LeaseToken,
    DateTime LeaseExpiresAtUtc,
    int AttemptCount,
    bool WasReclaimed);

public interface IReviewRunQueue
{
    Task<LeasedReviewRun?> TryClaimAsync(
        DateTime nowUtc,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken);

    Task<bool> TryRenewLeaseAsync(
    Guid reviewRunId,
    Guid leaseToken,
    DateTime nowUtc,
    TimeSpan leaseDuration,
    CancellationToken cancellationToken);

    Task<bool> TryFailAsync(
    Guid reviewRunId,
    Guid leaseToken,
    DateTime nowUtc,
    string errorCode,
    string errorMessage,
    DateTime? nextAttemptAtUtc,
    CancellationToken cancellationToken);
}
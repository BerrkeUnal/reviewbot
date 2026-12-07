namespace ReviewBot.Application.Persistence;

public interface IReviewCheckRunStore
{
    Task<bool> TryAttachAsync(
        Guid reviewRunId,
        Guid leaseToken,
        long checkRunId,
        string checkRunUrl,
        DateTime nowUtc,
        CancellationToken cancellationToken);
}
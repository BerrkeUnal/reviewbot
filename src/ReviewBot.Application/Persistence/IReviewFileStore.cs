using ReviewBot.Application.Reviews;

namespace ReviewBot.Application.Persistence;

public interface IReviewFileStore
{
    Task<bool> TrySaveAsync(
        Guid reviewRunId,
        Guid leaseToken,
        IReadOnlyList<PreparedReviewFile> files,
        DateTime nowUtc,
        CancellationToken cancellationToken);
}
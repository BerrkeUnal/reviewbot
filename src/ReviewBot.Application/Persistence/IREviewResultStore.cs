using ReviewBot.Contracts;

namespace ReviewBot.Application.Persistence;

public interface IReviewResultStore
{
    Task<bool> TryCompleteAsync(
        ReviewResult result,
        Guid leaseToken,
        DateTime completedAtUtc,
        CancellationToken cancellationToken);
}
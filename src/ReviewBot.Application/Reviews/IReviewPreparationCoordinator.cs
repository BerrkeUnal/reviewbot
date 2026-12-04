using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

public interface IReviewPreparationCoordinator
{
    // null: hazırlık sürerken worker lease'i kaybetti.
    Task<PreparedReview?> PrepareAsync(
        LeasedReviewRun leasedRun,
        AnalysisSettings settings,
        CancellationToken cancellationToken);
}
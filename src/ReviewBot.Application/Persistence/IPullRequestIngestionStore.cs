using ReviewBot.Application.GitHub;
using ReviewBot.Domain.GitHub;

namespace ReviewBot.Application.Persistence;

public enum PullRequestIngestionResult
{
    Queued,
    AlreadyScheduled,
    StaleEvent,
    DuplicateDelivery,
    PayloadMismatch
}

public interface IPullRequestIngestionStore
{
    Task<PullRequestIngestionResult> IngestAsync(
        WebhookDelivery delivery,
        GitHubPullRequestEvent pullRequestEvent,
        CancellationToken cancellationToken);
}
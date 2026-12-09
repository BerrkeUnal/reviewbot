using ReviewBot.Contracts;

namespace ReviewBot.Application.Persistence;

public sealed record ReviewRunContext(
    Guid ReviewRunId,
    long InstallationId,
    RepositoryReference Repository,
    PullRequestReference PullRequest,
    string CurrentPullRequestHeadSha,
    long? CheckRunId,
    string? CheckRunUrl);

public interface IReviewRunContextStore
{
    // İnceleme için GitHub tarafında gereken kimlikleri okur.
    // PullRequest.HeadSha incelenen commit'tir; CurrentPullRequestHeadSha
    // PR'ın en son bilinen head'idir (yeni push gelmişse farklıdır).
    Task<ReviewRunContext?> GetAsync(
        Guid reviewRunId,
        CancellationToken cancellationToken);
}

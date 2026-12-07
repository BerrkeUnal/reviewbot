using ReviewBot.Contracts;

namespace ReviewBot.Application.GitHub;

public enum GitHubCheckConclusion
{
    Success,
    Neutral,
    Failure
}

public sealed record GitHubCheckRunReference(long Id, string Url);

public interface IGitHubCheckRunPublisher
{
    Task<GitHubCheckRunReference> StartAsync(
        long installationId,
        string owner,
        string repository,
        string headSha,
        Guid reviewRunId,
        CancellationToken cancellationToken);

    Task CompleteAsync(
        long installationId,
        string owner,
        string repository,
        long checkRunId,
        ReviewResult result,
        GitHubCheckConclusion conclusion,
        CancellationToken cancellationToken);
}
using ReviewBot.Contracts;

namespace ReviewBot.Application.GitHub;

public enum GitHubCheckConclusion
{
    Success,
    Neutral,
    ActionRequired,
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
        CancellationToken cancellationToken,
        string? detailsUrl = null);

    // Analiz tamamlanamadığında Check Run'ı failure ile kapatır.
    // Zaten tamamlanmış bir Check Run'a dokunmaz.
    Task FailAsync(
        long installationId,
        string owner,
        string repository,
        long checkRunId,
        Guid reviewRunId,
        string errorCode,
        CancellationToken cancellationToken);
}
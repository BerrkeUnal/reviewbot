namespace ReviewBot.Application.GitHub;

public interface IGitHubInstallationTokenProvider
{
    Task<string> GetTokenAsync(
        long installationId,
        CancellationToken cancellationToken);
}
namespace ReviewBot.Infrastructure.GitHub;

public sealed record GitHubAppOptions(
    string ClientId,
    string PrivateKeyPath,
    string? PrivateKeyPem = null);
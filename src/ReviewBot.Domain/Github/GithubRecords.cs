namespace ReviewBot.Domain.GitHub;

public sealed class GitHubInstallation
{
    public long Id { get; set; }
    public string AccountLogin { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class GitHubRepository
{
    public Guid Id { get; set; }
    public long GitHubRepositoryId { get; set; }
    public long InstallationId { get; set; }
    public string Owner { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string DefaultBranch { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
}

public sealed class PullRequest
{
    public Guid Id { get; set; }
    public Guid RepositoryId { get; set; }
    public int Number { get; set; }
    public string HeadSha { get; set; } = string.Empty;
    public string BaseSha { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string State { get; set; } = "open";
    public DateTime UpdatedAtUtc { get; set; }
}
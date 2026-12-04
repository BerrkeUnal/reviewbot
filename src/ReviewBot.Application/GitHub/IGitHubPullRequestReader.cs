namespace ReviewBot.Application.GitHub;

public sealed record GitHubChangedFile(
    string Path,
    string Status,
    string? PreviousPath,
    string? Patch,
    int Additions,
    int Deletions);

public sealed record GitHubPullRequestSnapshot(
    string HeadSha,
    IReadOnlyList<GitHubChangedFile> Files,
    bool FilesTruncated);

public interface IGitHubPullRequestReader
{
    Task<GitHubPullRequestSnapshot> ReadAsync(
        long installationId,
        string owner,
        string repository,
        int pullNumber,
        string expectedHeadSha,
        CancellationToken cancellationToken);
}

public sealed class GitHubPullRequestReadException : Exception
{
    public GitHubPullRequestReadException(string errorCode)
        : base(errorCode)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}
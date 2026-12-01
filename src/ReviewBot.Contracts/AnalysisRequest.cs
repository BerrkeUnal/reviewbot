namespace ReviewBot.Contracts;

public sealed record AnalysisRequest(
    Guid ReviewId,
    long InstallationId,
    RepositoryReference Repository,
    PullRequestReference PullRequest,
    IReadOnlyList<ChangedFile> Files,
    AnalysisSettings AnalysisConfig
);

public sealed record RepositoryReference(
    string Owner,
    string Name,
    string DefaultBranch
);

public sealed record PullRequestReference(
    int Number,
    string HeadSha,
    string BaseSha,
    string Author
);

public sealed record ChangedFile(
    string Path,
    string Language,
    string? Patch,
    IReadOnlyList<int> ChangedLines,
    string? Context
);

public sealed record AnalysisSettings(
    IReadOnlyList<string> Categories,
    double MinConfidence,
    int MaxFindings,
    bool StrictMode
);
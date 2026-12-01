namespace ReviewBot.Contracts;

public sealed record ReviewListResponse(
    IReadOnlyList<ReviewListItem> Items,
    int Page,
    int PageSize,
    int TotalItems
);

public sealed record ReviewListItem(
    Guid ReviewId,
    RepositoryReference Repository,
    int PullRequestNumber,
    string PullRequestUrl,
    string HeadSha,
    string Status,
    IReadOnlyList<string> Languages,
    int? FindingCount,
    string? HighestSeverity,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt
);

public sealed record ReviewDetailResponse(
    Guid ReviewId,
    long InstallationId,
    RepositoryReference Repository,
    PullRequestReference PullRequest,
    string PullRequestUrl,
    string Status,
    IReadOnlyList<string> Languages,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    string? CheckRunUrl,
    ReviewResult? Result,
    string? ErrorCode,
    string? ErrorMessage
);

public sealed record FindingFeedbackRequest(
    string Label,
    string? Reason
);

public sealed record FindingFeedbackResponse(
    Guid FindingId,
    string Label,
    string? Reason,
    DateTimeOffset UpdatedAt
);
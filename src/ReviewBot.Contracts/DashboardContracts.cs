namespace ReviewBot.Contracts;

public sealed record DashboardSummaryResponse(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    int TotalReviews,
    int CompletedReviews,
    int PartialReviews,
    int FailedReviews,
    int TotalFindings,
    int OpenHighRiskFindings,
    double? AverageReviewDurationMs,
    double? MeanTimeToRemediateHours,
    double? FalsePositiveRate
);

public sealed record DashboardTrendsResponse(
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    IReadOnlyList<TrendPoint> Points
);

public sealed record TrendPoint(
    DateOnly DayUtc,
    int ReviewCount,
    int FindingCount,
    int HighRiskFindingCount
);

public sealed record DashboardCategoriesResponse(
    IReadOnlyList<CategoryCount> Categories,
    IReadOnlyList<SeverityCount> Severities,
    IReadOnlyList<LanguageCount> Languages
);

public sealed record CategoryCount(string Category, int Count);
public sealed record SeverityCount(string Severity, int Count);
public sealed record LanguageCount(string Language, int Count);

public sealed record RiskyFilesResponse(
    IReadOnlyList<RiskyFileItem> Items,
    string ScoreDescription
);

public sealed record RiskyFileItem(
    RepositoryReference Repository,
    string FilePath,
    int RiskScore,
    int OpenFindingCount,
    string HighestSeverity,
    DateTimeOffset LastSeenAt
);
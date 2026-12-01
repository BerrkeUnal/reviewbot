namespace ReviewBot.Contracts;

public sealed record ReviewResult(
    Guid ReviewId,
    string Status,
    string Summary,
    IReadOnlyList<Finding> Findings,
    ReviewUsage Usage,
    IReadOnlyList<string> Warnings,
    string ModelId,
    string PromptVersion,
    string TaxonomyVersion,
    DateTimeOffset RunAt
);

public sealed record Finding(
    Guid FindingId,
    string Category,
    string Severity,
    string? CweId,
    string FilePath,
    int StartLine,
    int EndLine,
    string Title,
    string Explanation,
    string Recommendation,
    double Confidence,
    string Evidence
);

public sealed record ReviewUsage(
    string Model,
    int? InputTokens,
    int? OutputTokens,
    long? LatencyMs,
    string? MeasurementNote
);
using ReviewBot.Contracts;

namespace ReviewBot.Application.Dashboard;

public sealed record ReviewListQuery(
    int Page = 1,
    int PageSize = 20,
    string? RepositoryOwner = null,
    string? RepositoryName = null,
    string? Language = null,
    string? Severity = null,
    string? Status = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    string SortBy = "createdAt",
    string SortDirection = "desc");

public interface IReviewQueryService
{
    Task<DashboardSummaryResponse> GetSummaryAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken);

    Task<DashboardTrendsResponse> GetTrendsAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken);

    Task<DashboardCategoriesResponse> GetCategoriesAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken);

    Task<RiskyFilesResponse> GetRiskyFilesAsync(
        int limit, CancellationToken cancellationToken);

    Task<ReviewListResponse> GetReviewsAsync(
        ReviewListQuery query, CancellationToken cancellationToken);

    Task<ReviewDetailResponse?> GetReviewAsync(
        Guid reviewId, CancellationToken cancellationToken);
}

public enum FeedbackOutcome
{
    Saved,
    Unchanged,
    FindingNotFound
}

public interface IFindingFeedbackStore
{
    Task<(FeedbackOutcome Outcome, FindingFeedbackResponse? Response)> SaveAsync(
        Guid findingId,
        string label,
        string? reason,
        DateTime nowUtc,
        CancellationToken cancellationToken);
}

public static class FeedbackRules
{
    public const int MaxReasonLength = 500;

    public static readonly IReadOnlySet<string> Labels =
        new HashSet<string>(StringComparer.Ordinal)
        {
            "true_positive", "false_positive", "unsure"
        };

    public static bool IsValid(string? label, string? reason) =>
        label is not null &&
        Labels.Contains(label) &&
        (reason is null || reason.Length <= MaxReasonLength);
}

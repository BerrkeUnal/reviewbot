using ReviewBot.Contracts;

namespace ReviewBot.Application.Dashboard;

public sealed record DashboardReviewRow(
    Guid ReviewId,
    Guid PullRequestId,
    RepositoryReference Repository,
    int PullRequestNumber,
    string HeadSha,
    string Status,
    DateTime CreatedAtUtc,
    DateTime? CompletedAtUtc);

public sealed record DashboardFileRow(
    Guid ReviewId,
    string Language,
    bool IsSkipped);

public sealed record DashboardFindingRow(
    Guid FindingId,
    Guid ReviewId,
    string Category,
    string Severity,
    string FilePath,
    string? FeedbackLabel,
    DateTime CreatedAtUtc);

public sealed record FindingState(bool IsOpen, DateTime? ClosedAtUtc);

// contracts/API.md kurallarının saf (DB'siz) hesaplaması. EF tarafı
// satırları yükler; tüm sayımlar burada yapılır ve birim test edilir.
public static class DashboardCalculator
{
    private static readonly string[] SeverityOrder =
        { "critical", "high", "medium", "low", "info" };

    public static DashboardSummaryResponse Summary(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFindingRow> findings,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc)
    {
        var inRange = InRange(reviews, fromUtc, toUtc);
        var inRangeIds = inRange.Select(review => review.ReviewId).ToHashSet();
        var rangeFindings = findings
            .Where(finding => inRangeIds.Contains(finding.ReviewId))
            .ToList();

        var finished = inRange
            .Where(review => review.Status is "completed" or "partial" &&
                             review.CompletedAtUtc is not null)
            .ToList();

        var states = FindingStates(reviews, findings);

        var openHighRisk = findings.Count(finding =>
            states[finding.FindingId].IsOpen && IsHighRisk(finding.Severity));

        var remediationHours = findings
            .Where(finding => states[finding.FindingId].ClosedAtUtc is not null)
            .Select(finding =>
                (states[finding.FindingId].ClosedAtUtc!.Value - finding.CreatedAtUtc).TotalHours)
            .ToList();

        var truePositives = rangeFindings.Count(f => f.FeedbackLabel == "true_positive");
        var falsePositives = rangeFindings.Count(f => f.FeedbackLabel == "false_positive");

        return new DashboardSummaryResponse(
            fromUtc,
            toUtc,
            inRange.Count,
            inRange.Count(review => review.Status == "completed"),
            inRange.Count(review => review.Status == "partial"),
            inRange.Count(review => review.Status == "failed"),
            rangeFindings.Count,
            openHighRisk,
            finished.Count == 0
                ? null
                : Math.Round(finished.Average(review =>
                    (review.CompletedAtUtc!.Value - review.CreatedAtUtc).TotalMilliseconds), 2),
            remediationHours.Count == 0
                ? null
                : Math.Round(remediationHours.Average(), 2),
            truePositives + falsePositives == 0
                ? null
                : Math.Round((double)falsePositives / (truePositives + falsePositives), 4));
    }

    public static DashboardTrendsResponse Trends(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFindingRow> findings,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc)
    {
        var inRange = InRange(reviews, fromUtc, toUtc);
        var reviewDay = inRange.ToDictionary(
            review => review.ReviewId,
            review => DateOnly.FromDateTime(review.CreatedAtUtc));

        // Bulgular, ait oldukları incelemenin oluşturulduğu güne yazılır;
        // böylece trend toplamları summary ile birebir tutar.
        var findingsByDay = findings
            .Where(finding => reviewDay.ContainsKey(finding.ReviewId))
            .GroupBy(finding => reviewDay[finding.ReviewId])
            .ToDictionary(group => group.Key, group => group.ToList());

        var reviewsByDay = inRange
            .GroupBy(review => DateOnly.FromDateTime(review.CreatedAtUtc))
            .ToDictionary(group => group.Key, group => group.Count());

        var points = new List<TrendPoint>();
        var firstDay = DateOnly.FromDateTime(fromUtc.UtcDateTime);
        var lastInstant = toUtc.UtcDateTime.AddTicks(-1);
        var lastDay = DateOnly.FromDateTime(lastInstant);

        for (var day = firstDay; day <= lastDay; day = day.AddDays(1))
        {
            var dayFindings = findingsByDay.GetValueOrDefault(day) ?? new List<DashboardFindingRow>();

            points.Add(new TrendPoint(
                day,
                reviewsByDay.GetValueOrDefault(day),
                dayFindings.Count,
                dayFindings.Count(finding => IsHighRisk(finding.Severity))));
        }

        return new DashboardTrendsResponse(fromUtc, toUtc, points);
    }

    public static DashboardCategoriesResponse Categories(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFileRow> files,
        IReadOnlyList<DashboardFindingRow> findings,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc)
    {
        var ids = InRange(reviews, fromUtc, toUtc)
            .Select(review => review.ReviewId)
            .ToHashSet();

        var rangeFindings = findings.Where(f => ids.Contains(f.ReviewId)).ToList();

        var categories = rangeFindings
            .GroupBy(finding => finding.Category)
            .Select(group => new CategoryCount(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Category, StringComparer.Ordinal)
            .ToList();

        var severities = SeverityOrder
            .Select(severity => new SeverityCount(
                severity, rangeFindings.Count(f => f.Severity == severity)))
            .Where(item => item.Count > 0)
            .ToList();

        // Diller: incelenen (atlanmamış) değişmiş dosya sayısı.
        var languages = files
            .Where(file => ids.Contains(file.ReviewId) && !file.IsSkipped)
            .GroupBy(file => file.Language)
            .Select(group => new LanguageCount(group.Key, group.Count()))
            .OrderByDescending(item => item.Count)
            .ThenBy(item => item.Language, StringComparer.Ordinal)
            .ToList();

        return new DashboardCategoriesResponse(categories, severities, languages);
    }

    public static RiskyFilesResponse RiskyFiles(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFindingRow> findings,
        int limit)
    {
        var states = FindingStates(reviews, findings);
        var reviewsById = reviews.ToDictionary(review => review.ReviewId);

        var items = findings
            .Where(finding => states[finding.FindingId].IsOpen)
            .GroupBy(finding => (
                Repository: reviewsById[finding.ReviewId].Repository,
                finding.FilePath))
            .Select(group =>
            {
                var critical = group.Count(f => f.Severity == "critical");
                var high = group.Count(f => f.Severity == "high");
                var medium = group.Count(f => f.Severity == "medium");
                var low = group.Count(f => f.Severity == "low");

                return new RiskyFileItem(
                    group.Key.Repository,
                    group.Key.FilePath,
                    Math.Min(100, 10 * critical + 5 * high + 2 * medium + low),
                    group.Count(),
                    HighestSeverity(group.Select(f => f.Severity)) ?? "info",
                    new DateTimeOffset(
                        DateTime.SpecifyKind(group.Max(f => f.CreatedAtUtc), DateTimeKind.Utc)));
            })
            .OrderByDescending(item => item.RiskScore)
            .ThenByDescending(item => item.LastSeenAt)
            .ThenBy(item => item.FilePath, StringComparer.Ordinal)
            .Take(limit)
            .ToList();

        return new RiskyFilesResponse(
            items,
            "Açık bulgular: critical=10, high=5, medium=2, low=1, info=0; toplam en fazla 100.");
    }

    public static ReviewListResponse ReviewList(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFileRow> files,
        IReadOnlyList<DashboardFindingRow> findings,
        ReviewListQuery query)
    {
        var languagesByReview = LanguagesByReview(files);
        var findingsByReview = findings
            .GroupBy(finding => finding.ReviewId)
            .ToDictionary(group => group.Key, group => group.ToList());

        IEnumerable<DashboardReviewRow> filtered = reviews;

        if (query.RepositoryOwner is not null)
        {
            filtered = filtered.Where(review =>
                string.Equals(review.Repository.Owner, query.RepositoryOwner, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(review.Repository.Name, query.RepositoryName, StringComparison.OrdinalIgnoreCase));
        }

        if (query.Status is not null)
            filtered = filtered.Where(review => review.Status == query.Status);

        if (query.FromUtc is { } from)
            filtered = filtered.Where(review => review.CreatedAtUtc >= from.UtcDateTime);

        if (query.ToUtc is { } to)
            filtered = filtered.Where(review => review.CreatedAtUtc < to.UtcDateTime);

        if (query.Language is not null)
        {
            filtered = filtered.Where(review =>
                languagesByReview.GetValueOrDefault(review.ReviewId)?.Contains(query.Language) == true);
        }

        if (query.Severity is not null)
        {
            filtered = filtered.Where(review =>
                findingsByReview.GetValueOrDefault(review.ReviewId)?
                    .Any(finding => finding.Severity == query.Severity) == true);
        }

        var items = filtered
            .Select(review =>
            {
                var hasResult = review.Status is "completed" or "partial";
                var reviewFindings = findingsByReview.GetValueOrDefault(review.ReviewId)
                    ?? new List<DashboardFindingRow>();

                return new ReviewListItem(
                    review.ReviewId,
                    review.Repository,
                    review.PullRequestNumber,
                    PullRequestUrl(review.Repository, review.PullRequestNumber),
                    review.HeadSha,
                    review.Status,
                    languagesByReview.GetValueOrDefault(review.ReviewId) ?? new List<string>(),
                    hasResult ? reviewFindings.Count : null,
                    hasResult ? HighestSeverity(reviewFindings.Select(f => f.Severity)) : null,
                    Utc(review.CreatedAtUtc),
                    review.CompletedAtUtc is { } completed ? Utc(completed) : null);
            });

        var descending = query.SortDirection == "desc";

        items = query.SortBy switch
        {
            "completedAt" => descending
                ? items.OrderByDescending(item => item.CompletedAt)
                : items.OrderBy(item => item.CompletedAt),
            "findingCount" => descending
                ? items.OrderByDescending(item => item.FindingCount)
                : items.OrderBy(item => item.FindingCount),
            _ => descending
                ? items.OrderByDescending(item => item.CreatedAt)
                : items.OrderBy(item => item.CreatedAt)
        };

        var all = items.ToList();

        var page = all
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToList();

        return new ReviewListResponse(page, query.Page, query.PageSize, all.Count);
    }

    // Bir bulgu, aynı PR'ın sonraki tamamlanmış (completed) incelemesinde
    // aynı dosya+kategori ile tekrar görülmezse kapanmış sayılır; kapanış
    // zamanı o incelemenin tamamlanma zamanıdır. PR'ın en son sonuçlanan
    // incelemesindeki bulgular açıktır. Arada tekrar eden eski kayıtlar
    // ne açık ne kapalı sayılır (aynı bulgunun kopyasıdır).
    public static IReadOnlyDictionary<Guid, FindingState> FindingStates(
        IReadOnlyList<DashboardReviewRow> reviews,
        IReadOnlyList<DashboardFindingRow> findings)
    {
        var states = new Dictionary<Guid, FindingState>();
        var findingsByReview = findings
            .GroupBy(finding => finding.ReviewId)
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var pullRequest in reviews
                     .Where(review => review.Status is "completed" or "partial")
                     .GroupBy(review => review.PullRequestId))
        {
            var ordered = pullRequest
                .OrderBy(review => review.CreatedAtUtc)
                .ThenBy(review => review.ReviewId)
                .ToList();

            for (var index = 0; index < ordered.Count; index++)
            {
                var review = ordered[index];
                var reviewFindings = findingsByReview.GetValueOrDefault(review.ReviewId);

                if (reviewFindings is null)
                    continue;

                if (index == ordered.Count - 1)
                {
                    foreach (var finding in reviewFindings)
                        states[finding.FindingId] = new FindingState(true, null);

                    continue;
                }

                var verifier = ordered
                    .Skip(index + 1)
                    .FirstOrDefault(next => next.Status == "completed");

                var nextFingerprints = verifier is null
                    ? null
                    : (findingsByReview.GetValueOrDefault(verifier.ReviewId) ?? new List<DashboardFindingRow>())
                        .Select(Fingerprint)
                        .ToHashSet(StringComparer.Ordinal);

                foreach (var finding in reviewFindings)
                {
                    states[finding.FindingId] =
                        nextFingerprints is not null && !nextFingerprints.Contains(Fingerprint(finding))
                            ? new FindingState(false, verifier!.CompletedAtUtc ?? verifier.CreatedAtUtc)
                            : new FindingState(false, null);
                }
            }
        }

        // Sonuçlanmamış incelemeye ait bulgu olmaz; yine de eksik anahtar
        // kalmasın.
        foreach (var finding in findings)
            states.TryAdd(finding.FindingId, new FindingState(false, null));

        return states;
    }

    public static Dictionary<Guid, List<string>> LanguagesByReview(
        IReadOnlyList<DashboardFileRow> files) =>
        files
            .Where(file => !file.IsSkipped)
            .GroupBy(file => file.ReviewId)
            .ToDictionary(
                group => group.Key,
                group => group
                    .Select(file => file.Language)
                    .Distinct(StringComparer.Ordinal)
                    .OrderBy(language => language, StringComparer.Ordinal)
                    .ToList());

    public static string? HighestSeverity(IEnumerable<string> severities)
    {
        var set = severities.ToHashSet(StringComparer.Ordinal);
        return SeverityOrder.FirstOrDefault(set.Contains);
    }

    public static string PullRequestUrl(RepositoryReference repository, int number) =>
        $"https://github.com/{repository.Owner}/{repository.Name}/pull/{number}";

    public static DateTimeOffset Utc(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static List<DashboardReviewRow> InRange(
        IReadOnlyList<DashboardReviewRow> reviews,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc) =>
        reviews
            .Where(review => review.CreatedAtUtc >= fromUtc.UtcDateTime &&
                             review.CreatedAtUtc < toUtc.UtcDateTime)
            .ToList();

    private static bool IsHighRisk(string severity) =>
        severity is "critical" or "high";

    private static string Fingerprint(DashboardFindingRow finding) =>
        finding.FilePath + "\u001f" + finding.Category;
}

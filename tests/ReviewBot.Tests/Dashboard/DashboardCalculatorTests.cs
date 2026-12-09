using ReviewBot.Application.Dashboard;
using ReviewBot.Contracts;

namespace ReviewBot.Tests.Dashboard;

public sealed class DashboardCalculatorTests
{
    private static readonly RepositoryReference Repo = new("octo", "repo", "main");
    private static readonly DateTime Day1 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid PrA = Guid.NewGuid();
    private static readonly Guid PrB = Guid.NewGuid();

    private static DashboardReviewRow Review(Guid pr, int number, string status, DateTime created, int durationMinutes = 2) =>
        new(Guid.NewGuid(), pr, Repo, number, new string('a', 40), status, created,
            status is "queued" or "running" ? null : created.AddMinutes(durationMinutes));

    private static DashboardFindingRow Finding(DashboardReviewRow review, string severity,
        string path = "src/A.cs", string category = "sql_injection", string? feedback = null) =>
        new(Guid.NewGuid(), review.ReviewId, category, severity, path, feedback, review.CreatedAtUtc);

    [Fact]
    public void Summary_CountsRangeAndRemediation()
    {
        // PR A: ilk incelemede SQLi + XSS, ikinci incelemede yalnızca XSS kalıyor.
        var first = Review(PrA, 1, "completed", Day1);
        var second = Review(PrA, 1, "completed", Day1.AddHours(5));
        var failed = Review(PrB, 2, "failed", Day1.AddHours(1));
        var outside = Review(PrB, 2, "completed", Day1.AddDays(-40));

        var sqli = Finding(first, "high", feedback: "true_positive");
        var xssOld = Finding(first, "medium", category: "xss", feedback: "false_positive");
        var xssNew = Finding(second, "critical", category: "xss");

        var reviews = new[] { first, second, failed, outside };
        var findings = new[] { sqli, xssOld, xssNew };

        var summary = DashboardCalculator.Summary(
            reviews, findings,
            new DateTimeOffset(Day1.Date), new DateTimeOffset(Day1.Date.AddDays(1)));

        Assert.Equal(3, summary.TotalReviews);
        Assert.Equal(2, summary.CompletedReviews);
        Assert.Equal(1, summary.FailedReviews);
        Assert.Equal(3, summary.TotalFindings);

        // Yalnızca son incelemedeki critical XSS açık.
        Assert.Equal(1, summary.OpenHighRiskFindings);

        // SQLi ikinci incelemenin tamamlanmasıyla kapandı: 5 saat + 2 dk.
        Assert.Equal(5.03, summary.MeanTimeToRemediateHours);
        Assert.Equal(0.5, summary.FalsePositiveRate);
        Assert.Equal(120_000, summary.AverageReviewDurationMs);
    }

    [Fact]
    public void Summary_PartialReviewDoesNotVerifyClosure()
    {
        var first = Review(PrA, 1, "completed", Day1);
        var partial = Review(PrA, 1, "partial", Day1.AddHours(1));
        var finding = Finding(first, "high");

        var states = DashboardCalculator.FindingStates(new[] { first, partial }, new[] { finding });

        Assert.False(states[finding.FindingId].IsOpen);
        Assert.Null(states[finding.FindingId].ClosedAtUtc);
    }

    [Fact]
    public void Trends_FillEveryDayAndMatchSummaryTotals()
    {
        var a = Review(PrA, 1, "completed", Day1);
        var b = Review(PrB, 2, "completed", Day1.AddDays(2));
        var findings = new[] { Finding(a, "high"), Finding(b, "low"), Finding(b, "info") };

        var from = new DateTimeOffset(Day1.Date);
        var to = from.AddDays(3);

        var trends = DashboardCalculator.Trends(new[] { a, b }, findings, from, to);
        var summary = DashboardCalculator.Summary(new[] { a, b }, findings, from, to);

        Assert.Equal(3, trends.Points.Count);
        Assert.Equal(new[] { 1, 0, 1 }, trends.Points.Select(p => p.ReviewCount));
        Assert.Equal(new[] { 1, 0, 2 }, trends.Points.Select(p => p.FindingCount));
        Assert.Equal(new[] { 1, 0, 0 }, trends.Points.Select(p => p.HighRiskFindingCount));
        Assert.Equal(summary.TotalFindings, trends.Points.Sum(p => p.FindingCount));
    }

    [Fact]
    public void RiskyFiles_UsesContractScoreOnOpenFindings()
    {
        var review = Review(PrA, 1, "completed", Day1);
        var findings = Enumerable.Range(0, 12)
            .Select(_ => Finding(review, "critical", "src/Hot.cs"))
            .Append(Finding(review, "medium", "src/Warm.cs"))
            .Append(Finding(review, "low", "src/Warm.cs"))
            .ToArray();

        var risky = DashboardCalculator.RiskyFiles(new[] { review }, findings, 20);

        Assert.Equal("src/Hot.cs", risky.Items[0].FilePath);
        Assert.Equal(100, risky.Items[0].RiskScore);
        Assert.Equal("critical", risky.Items[0].HighestSeverity);
        Assert.Equal(3, risky.Items[1].RiskScore);
        Assert.Equal(2, risky.Items[1].OpenFindingCount);
    }

    [Fact]
    public void ReviewList_FiltersSortsAndPages()
    {
        var completed = Review(PrA, 1, "completed", Day1);
        var running = Review(PrB, 2, "running", Day1.AddHours(1));
        var failed = Review(PrB, 3, "failed", Day1.AddHours(2));

        var files = new[]
        {
            new DashboardFileRow(completed.ReviewId, "csharp", false),
            new DashboardFileRow(completed.ReviewId, "python", true),
            new DashboardFileRow(running.ReviewId, "java", false)
        };

        var findings = new[] { Finding(completed, "high"), Finding(completed, "low") };
        var reviews = new[] { completed, running, failed };

        var all = DashboardCalculator.ReviewList(reviews, files, findings, new ReviewListQuery());

        Assert.Equal(3, all.TotalItems);
        Assert.Equal(failed.ReviewId, all.Items[0].ReviewId);
        Assert.Null(all.Items[0].FindingCount);

        var item = all.Items.Single(i => i.ReviewId == completed.ReviewId);
        Assert.Equal(2, item.FindingCount);
        Assert.Equal("high", item.HighestSeverity);
        Assert.Equal(new[] { "csharp" }, item.Languages);
        Assert.Equal("https://github.com/octo/repo/pull/1", item.PullRequestUrl);

        var bySeverity = DashboardCalculator.ReviewList(reviews, files, findings,
            new ReviewListQuery(Severity: "high"));
        Assert.Equal(completed.ReviewId, Assert.Single(bySeverity.Items).ReviewId);

        var byLanguage = DashboardCalculator.ReviewList(reviews, files, findings,
            new ReviewListQuery(Language: "java"));
        Assert.Equal(running.ReviewId, Assert.Single(byLanguage.Items).ReviewId);

        var paged = DashboardCalculator.ReviewList(reviews, files, findings,
            new ReviewListQuery(Page: 2, PageSize: 2, SortDirection: "asc"));
        Assert.Equal(3, paged.TotalItems);
        Assert.Equal(failed.ReviewId, Assert.Single(paged.Items).ReviewId);
    }
}

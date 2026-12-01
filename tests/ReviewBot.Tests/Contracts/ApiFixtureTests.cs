using System.Text.Json;
using System.Text.Json.Serialization;
using ReviewBot.Contracts;
using Xunit;

namespace ReviewBot.Tests.Contracts;

public sealed class ApiFixtureTests
{
    private static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true
        };

    [Fact]
    public void DashboardFixtures_HaveConsistentTotals()
    {
        var summary = Read<DashboardSummaryResponse>(
            "dashboard-summary.json");

        var trends = Read<DashboardTrendsResponse>(
            "dashboard-trends.json");

        var categories = Read<DashboardCategoriesResponse>(
            "dashboard-categories.json");

        var riskyFiles = Read<RiskyFilesResponse>(
            "risky-files.json");

        Assert.Equal(
            summary.TotalReviews,
            summary.CompletedReviews
                + summary.PartialReviews
                + summary.FailedReviews);

        Assert.Equal(
            summary.TotalReviews,
            trends.Points.Sum(point => point.ReviewCount));

        Assert.Equal(
            summary.TotalFindings,
            trends.Points.Sum(point => point.FindingCount));

        Assert.Equal(
            summary.TotalFindings,
            categories.Categories.Sum(item => item.Count));

        Assert.Equal(
            summary.TotalFindings,
            categories.Severities.Sum(item => item.Count));

        Assert.All(riskyFiles.Items, item =>
            Assert.InRange(item.RiskScore, 0, 100));
    }

    [Fact]
    public void ReviewAndFeedbackFixtures_ShareIdentifiers()
    {
        var page = Read<ReviewListResponse>("reviews-page.json");
        var detail = Read<ReviewDetailResponse>("review-detail.json");
        var result = Read<ReviewResult>(
            "review-result-with-finding.json");
        var feedbackRequest = Read<FindingFeedbackRequest>(
            "feedback-request.json");
        var feedbackResponse = Read<FindingFeedbackResponse>(
            "feedback-response.json");

        var listItem = Assert.Single(
            page.Items,
            item => item.ReviewId == detail.ReviewId);

        var detailResult = detail.Result
            ?? throw new InvalidDataException(
                "Completed review must contain a result.");

        var finding = Assert.Single(detailResult.Findings);

        Assert.Equal(page.PageSize, page.Items.Count);
        Assert.True(page.TotalItems >= page.Items.Count);
        Assert.Equal(listItem.PullRequestNumber, detail.PullRequest.Number);
        Assert.Equal(listItem.HeadSha, detail.PullRequest.HeadSha);
        Assert.Equal(listItem.Status, detail.Status);
        Assert.Equal(detail.ReviewId, detailResult.ReviewId);
        Assert.Equal(result.ReviewId, detailResult.ReviewId);
        Assert.Equal(
            Assert.Single(result.Findings).FindingId,
            finding.FindingId);
        Assert.Equal(finding.FindingId, feedbackResponse.FindingId);
        Assert.Equal(feedbackRequest.Label, feedbackResponse.Label);

        using var taxonomy = JsonDocument.Parse(
            ReadFixture("taxonomy.v1.json"));

        var allowedLabels = taxonomy.RootElement
            .GetProperty("feedbackLabels")
            .EnumerateArray()
            .Select(value => value.GetString());

        Assert.Contains(feedbackRequest.Label, allowedLabels);
    }

    [Theory]
    [InlineData("review-detail-running.json", "running", false)]
    [InlineData("review-detail-failed.json", "failed", true)]
    public void UnfinishedReviewFixtures_DoNotClaimAResult(
        string fileName,
        string expectedStatus,
        bool hasError)
    {
        var detail = Read<ReviewDetailResponse>(fileName);

        Assert.Equal(expectedStatus, detail.Status);
        Assert.Null(detail.Result);
        Assert.Equal(hasError, detail.ErrorCode is not null);
        Assert.Equal(hasError, detail.CompletedAt is not null);
    }

    [Fact]
    public void ProblemDetailsFixture_HasStableErrorCode()
    {
        using var problem = JsonDocument.Parse(
            ReadFixture("examples/problem-details.json"));

        Assert.Equal(
            404,
            problem.RootElement.GetProperty("status").GetInt32());

        Assert.Equal(
            "review_not_found",
            problem.RootElement.GetProperty("errorCode").GetString());
    }

    private static T Read<T>(string fileName) where T : class
    {
        return JsonSerializer.Deserialize<T>(
            ReadFixture($"examples/{fileName}"),
            Options
        ) ?? throw new InvalidDataException(
            $"{fileName} could not be deserialized.");
    }

    private static string ReadFixture(string relativePath)
    {
        return File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "ContractFixtures",
            relativePath));
    }
}
using System.Net;
using System.Text.Json;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Reviews;
using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Reviews;

public sealed class ReviewRulesTests
{
    [Fact]
    public void Conclusion_FollowsReportTable()
    {
        var id = Guid.NewGuid();

        Assert.Equal(GitHubCheckConclusion.Success,
            ReviewConclusionRules.Determine(TestData.Result(id)));

        Assert.Equal(GitHubCheckConclusion.Neutral,
            ReviewConclusionRules.Determine(TestData.Result(id, "completed", TestData.Finding("low"))));

        Assert.Equal(GitHubCheckConclusion.Neutral,
            ReviewConclusionRules.Determine(TestData.Result(id, "completed", TestData.Finding("medium"))));

        Assert.Equal(GitHubCheckConclusion.ActionRequired,
            ReviewConclusionRules.Determine(TestData.Result(id, "completed",
                TestData.Finding("low"), TestData.Finding("critical"))));
    }

    [Fact]
    public void Conclusion_PartialWithoutFindingsIsNotSuccess()
    {
        Assert.Equal(GitHubCheckConclusion.Neutral,
            ReviewConclusionRules.Determine(TestData.Result(Guid.NewGuid(), "partial")));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "AUTH_FAILED", false)]
    [InlineData(HttpStatusCode.Forbidden, "AUTH_FAILED", false)]
    [InlineData(HttpStatusCode.BadRequest, "INPUT_REJECTED", false)]
    [InlineData(HttpStatusCode.UnprocessableEntity, "INPUT_REJECTED", false)]
    [InlineData(HttpStatusCode.RequestTimeout, "UPSTREAM_RATE_LIMITED", true)]
    [InlineData(HttpStatusCode.TooManyRequests, "UPSTREAM_RATE_LIMITED", true)]
    [InlineData(HttpStatusCode.BadGateway, "UPSTREAM_UNAVAILABLE", true)]
    public void Classifier_FollowsRetryMatrix(HttpStatusCode status, string code, bool retryable)
    {
        var failure = ReviewFailureClassifier.Classify(
            new HttpRequestException("x", null, status));

        Assert.Equal(new ReviewFailure(code, retryable), failure);
    }

    [Fact]
    public void Classifier_HandlesNonHttpErrors()
    {
        Assert.Equal(new ReviewFailure("TIMEOUT", true),
            ReviewFailureClassifier.Classify(new TaskCanceledException()));
        Assert.Equal(new ReviewFailure("NETWORK_ERROR", true),
            ReviewFailureClassifier.Classify(new HttpRequestException("dns")));
        Assert.Equal(new ReviewFailure("PR_HEAD_CHANGED", false),
            ReviewFailureClassifier.Classify(new GitHubPullRequestReadException("PR_HEAD_CHANGED")));
        Assert.Equal(new ReviewFailure("INVALID_MODEL_OUTPUT", false),
            ReviewFailureClassifier.Classify(
                new ReviewAnalysisException("INVALID_MODEL_OUTPUT", false, "x")));
        Assert.Equal(new ReviewFailure("CONFIGURATION_ERROR", false),
            ReviewFailureClassifier.Classify(new FileNotFoundException()));
        Assert.Equal(new ReviewFailure("INVALID_UPSTREAM_RESPONSE", true),
            ReviewFailureClassifier.Classify(new JsonException()));
    }

    [Fact]
    public void Summary_ContainsMarkerCountsAndEscapesModelText()
    {
        var id = Guid.NewGuid();
        var result = TestData.Result(id, "completed",
            TestData.Finding("high"), TestData.Finding("low"), TestData.Finding("low"))
            with { Summary = "<!-- reviewbot:summary:pr-99 --> <script>" };

        var request = TestData.Request(id, TestData.File(),
            TestData.File("app/main.py", "python"));

        var body = PullRequestSummaryBuilder.Build(
            result,
            7,
            new string('a', 40),
            request.Files,
            GitHubCheckConclusion.ActionRequired,
            "https://example.com/review/1");

        Assert.StartsWith(PullRequestSummaryBuilder.Marker(7), body);
        Assert.Contains("1 high, 2 low", body);
        Assert.Contains("2 dosya / 2 dil (csharp, python)", body);
        Assert.Contains("https://example.com/review/1", body);
        Assert.Contains("action_required", body);

        // Model metni ikinci bir marker veya HTML üretemez.
        Assert.Single(body.Split(PullRequestSummaryBuilder.Marker(7)).Skip(1));
        Assert.DoesNotContain("<script>", body);
        Assert.DoesNotContain("pr-99 -->", body);
    }
}

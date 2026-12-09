using System.Net;
using System.Text;
using System.Text.Json;
using ReviewBot.Application.GitHub;
using ReviewBot.Infrastructure.GitHub;
using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubPublishingTests
{
    private const string Marker = "<!-- reviewbot:summary:pr-7 -->";

    [Fact]
    public async Task CommentUpsert_CreatesCommentWhenNoneExists()
    {
        var handler = new Handler(_ => Json("[]"));
        var publisher = new GitHubPullRequestCommentPublisher(new Factory(handler), new Tokens());

        await publisher.UpsertAsync(123, "octo", "repo", 7, Marker, Marker + "\nözet", default);

        var post = handler.Requests.Last();
        Assert.Equal(HttpMethod.Post, post.Method);
        Assert.Equal("/repos/octo/repo/issues/7/comments", post.Path);
        using var json = JsonDocument.Parse(post.Body);
        Assert.Equal(Marker + "\nözet", json.RootElement.GetProperty("body").GetString());
    }

    [Fact]
    public async Task CommentUpsert_UpdatesBotCommentAndIgnoresHumanQuote()
    {
        var comments = $$"""
            [
              { "id": 1, "body": "{{Marker}} alıntı", "user": { "type": "User" } },
              { "id": 2, "body": "{{Marker}} eski özet", "user": { "type": "Bot" } }
            ]
            """;

        var handler = new Handler(_ => Json(comments));
        var publisher = new GitHubPullRequestCommentPublisher(new Factory(handler), new Tokens());

        await publisher.UpsertAsync(123, "octo", "repo", 7, Marker, Marker + "\nyeni", default);

        var patch = handler.Requests.Last();
        Assert.Equal(HttpMethod.Patch, patch.Method);
        Assert.Equal("/repos/octo/repo/issues/comments/2", patch.Path);
    }

    [Fact]
    public async Task CheckComplete_SendsActionRequiredWithDetailsUrl()
    {
        var reviewId = Guid.NewGuid();
        var handler = new Handler(request => request.Method == HttpMethod.Get
            ? Json(CheckState(reviewId, "in_progress", 0))
            : Json("{}"));

        var publisher = new GitHubCheckRunPublisher(new Factory(handler), new Tokens(), TimeProvider.System);
        var result = TestData.Result(reviewId, "completed", TestData.Finding("critical"));

        await publisher.CompleteAsync(123, "octo", "repo", 456, result,
            GitHubCheckConclusion.ActionRequired, default, "https://example.com/r/1");

        using var body = JsonDocument.Parse(handler.Requests.Last().Body);
        Assert.Equal("action_required", body.RootElement.GetProperty("conclusion").GetString());
        Assert.Equal("https://example.com/r/1", body.RootElement.GetProperty("details_url").GetString());

        var annotation = body.RootElement.GetProperty("output").GetProperty("annotations")[0];
        Assert.Equal("failure", annotation.GetProperty("annotation_level").GetString());
        Assert.StartsWith("CWE-89", annotation.GetProperty("raw_details").GetString());
    }

    [Fact]
    public async Task CheckComplete_RejectsActionRequiredWithoutDetailsUrl()
    {
        var publisher = new GitHubCheckRunPublisher(
            new Factory(new Handler(_ => Json("{}"))), new Tokens(), TimeProvider.System);

        await Assert.ThrowsAsync<ArgumentException>(() => publisher.CompleteAsync(
            123, "octo", "repo", 456,
            TestData.Result(Guid.NewGuid(), "completed", TestData.Finding("high")),
            GitHubCheckConclusion.ActionRequired, default));
    }

    [Fact]
    public async Task CheckFail_ClosesInProgressRunButLeavesCompletedRunAlone()
    {
        var reviewId = Guid.NewGuid();

        var running = new Handler(request => request.Method == HttpMethod.Get
            ? Json(CheckState(reviewId, "in_progress", 0))
            : Json("{}"));

        await new GitHubCheckRunPublisher(new Factory(running), new Tokens(), TimeProvider.System)
            .FailAsync(123, "octo", "repo", 456, reviewId, "TIMEOUT", default);

        using (var body = JsonDocument.Parse(running.Requests.Last().Body))
        {
            Assert.Equal("failure", body.RootElement.GetProperty("conclusion").GetString());
            Assert.Contains("TIMEOUT", body.RootElement.GetProperty("output").GetProperty("summary").GetString());
        }

        var completed = new Handler(_ => Json(CheckState(reviewId, "completed", 0)));

        await new GitHubCheckRunPublisher(new Factory(completed), new Tokens(), TimeProvider.System)
            .FailAsync(123, "octo", "repo", 456, reviewId, "TIMEOUT", default);

        Assert.All(completed.Requests, request => Assert.Equal(HttpMethod.Get, request.Method));
    }

    private static string CheckState(Guid reviewId, string status, int annotations) =>
        JsonSerializer.Serialize(new
        {
            id = 456,
            external_id = reviewId.ToString("D"),
            status,
            conclusion = status == "completed" ? "success" : null,
            output = new { annotations_count = annotations }
        });

    private static HttpResponseMessage Json(string json) =>
        new(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private sealed record Sent(HttpMethod Method, string Path, string Body);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Sent> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);

            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add(new Sent(request.Method, request.RequestUri!.AbsolutePath, body));
            return respond(request);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("https://api.github.com/") };
    }

    private sealed class Tokens : IGitHubInstallationTokenProvider
    {
        public Task<string> GetTokenAsync(long installationId, CancellationToken cancellationToken) =>
            Task.FromResult("test-token");
    }
}

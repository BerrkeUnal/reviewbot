using System.Net;
using System.Text;
using System.Text.Json;
using ReviewBot.Application.GitHub;
using ReviewBot.Infrastructure.GitHub;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubPullRequestReaderTests
{
    private const string PullPath = "/repos/acme/project/pulls/7";
    private static readonly string HeadSha = new('a', 40);

    [Fact]
    public async Task ReadAsync_ReadsAllPagesAndAllowsMissingPatch()
    {
        var calls = new List<string>();

        var firstPage = Enumerable.Range(0, 100)
            .Select(i => new
            {
                filename = $"src/File{i}.cs",
                status = "modified",
                additions = 1,
                deletions = 0,
                patch = "@@ -0,0 +1 @@\n+ok"
            })
            .ToArray();

        using var httpFactory = new StubHttpClientFactory(request =>
        {
            var path = request.RequestUri!.PathAndQuery;
            calls.Add(path);

            if (path == PullPath)
                return Metadata(HeadSha);

            if (path == PullPath + "/files?per_page=100&page=1")
                return Json(firstPage);

            if (path == PullPath + "/files?per_page=100&page=2")
            {
                return Json(new[]
                {
                    new
                    {
                        filename = "src/Renamed.cs",
                        status = "renamed",
                        previous_filename = "src/Old.cs",
                        additions = 2,
                        deletions = 1
                    }
                });
            }

            throw new InvalidOperationException($"Beklenmeyen yol: {path}");
        });

        var reader = new GitHubPullRequestReader(
            httpFactory,
            new StubTokenProvider());

        var snapshot = await reader.ReadAsync(
            42,
            "acme",
            "project",
            7,
            HeadSha,
            CancellationToken.None);

        Assert.Equal(HeadSha, snapshot.HeadSha);
        Assert.False(snapshot.FilesTruncated);
        Assert.Equal(101, snapshot.Files.Count);
        Assert.Equal("src/Old.cs", snapshot.Files[100].PreviousPath);
        Assert.Null(snapshot.Files[100].Patch);
        Assert.Equal(4, calls.Count); // PR, iki dosya sayfası, PR
    }

    [Fact]
    public async Task ReadAsync_RejectsHeadChangedDuringFileFetch()
    {
        var metadataCalls = 0;

        using var httpFactory = new StubHttpClientFactory(request =>
        {
            var path = request.RequestUri!.PathAndQuery;

            if (path == PullPath)
            {
                metadataCalls++;

                return Metadata(
                    metadataCalls == 1
                        ? HeadSha
                        : new string('b', 40));
            }

            if (path == PullPath + "/files?per_page=100&page=1")
            {
                return Json(new[]
                {
                    new
                    {
                        filename = "src/Program.cs",
                        status = "modified",
                        additions = 1,
                        deletions = 0,
                        patch = "@@ -1 +1 @@\n-old\n+new"
                    }
                });
            }

            throw new InvalidOperationException($"Beklenmeyen yol: {path}");
        });

        var reader = new GitHubPullRequestReader(
            httpFactory,
            new StubTokenProvider());

        var error = await Assert.ThrowsAsync<
            GitHubPullRequestReadException>(
            () => reader.ReadAsync(
                42,
                "acme",
                "project",
                7,
                HeadSha,
                CancellationToken.None));

        Assert.Equal("PR_HEAD_CHANGED", error.ErrorCode);
        Assert.Equal(2, metadataCalls);
    }

    private static HttpResponseMessage Metadata(string sha) =>
        Json(new
        {
            head = new { sha },
            state = "open",
            draft = false
        });

    private static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(value),
                Encoding.UTF8,
                "application/json")
        };

    private sealed class StubTokenProvider
        : IGitHubInstallationTokenProvider
    {
        public Task<string> GetTokenAsync(
            long installationId,
            CancellationToken cancellationToken) =>
            Task.FromResult("test-token");
    }

    private sealed class StubHttpClientFactory(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
        : IHttpClientFactory, IDisposable
    {
        private readonly StubHandler _handler = new(respond);

        public HttpClient CreateClient(string name)
        {
            Assert.Equal("GitHubApi", name);

            return new HttpClient(_handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://api.github.com/")
            };
        }

        public void Dispose() => _handler.Dispose();
    }

    private sealed class StubHandler(
        Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.Headers.Authorization?.Scheme != "Bearer" ||
                request.Headers.Authorization.Parameter != "test-token")
            {
                throw new InvalidOperationException(
                    "GitHub isteğinde installation token eksik.");
            }

            return Task.FromResult(respond(request));
        }
    }
}
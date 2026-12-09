using System.Net;
using System.Text.Json;
using ReviewBot.Application.GitHub;
using ReviewBot.Contracts;
using ReviewBot.Infrastructure.GitHub;
using Xunit;

namespace ReviewBot.Tests.GitHub;

public sealed class GitHubCheckRunPublisherTests
{
    private sealed class StubClientFactory(
    HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name)
        {
            Assert.Equal("GitHubApi", name);

            return new HttpClient(handler, disposeHandler: false)
            {
                BaseAddress = new Uri("https://api.github.com/")
            };
        }
    }

    private sealed class StubTokenProvider
        : IGitHubInstallationTokenProvider
    {
        public Task<string> GetTokenAsync(
            long installationId,
            CancellationToken cancellationToken)
        {
            Assert.Equal(123, installationId);
            return Task.FromResult("test-token");
        }
    }
    [Fact]
    public async Task StartAndComplete_ResumesAfterAppliedPatchWithoutDuplicateAnnotations()
    {
        var handler = new RecordingHandler();
        var publisher = new GitHubCheckRunPublisher(
            new StubClientFactory(handler),
            new StubTokenProvider(),
            TimeProvider.System);

        var reviewId = Guid.NewGuid();

        var check = await publisher.StartAsync(
            123,
            "octo",
            "repo",
            new string('a', 40),
            reviewId,
            CancellationToken.None);
        var reused = await publisher.StartAsync(
    123,
    "octo",
    "repo",
    new string('a', 40),
    reviewId,
    CancellationToken.None);

        Assert.Equal(check, reused);
        Assert.Equal(456, check.Id);
        Assert.Equal(
            "https://github.com/octo/repo/runs/456",
            check.Url);

        var findings = Enumerable.Range(1, 51)
            .Select(line => new Finding(
                Guid.NewGuid(),
                "security",
                "high",
                null,
                "src/sample.cs",
                line,
                line,
                $"Bulgu {line}",
                "Sorunun açıklaması.",
                "Düzeltme önerisi.",
                0.9,
                $"Satır {line}"))
            .ToArray();

        var result = new ReviewResult(
            reviewId,
            "completed",
            "İnceleme tamamlandı.",
            findings,
            new ReviewUsage("test-model", 10, 5, 100, null),
            Array.Empty<string>(),
            "test-model",
            "prompt-v1",
            "taxonomy-v1",
            DateTimeOffset.UtcNow);

        handler.FailAfterFirstPatch = true;

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            publisher.CompleteAsync(
                123,
                "octo",
                "repo",
                check.Id,
                result,
                GitHubCheckConclusion.Neutral,
                CancellationToken.None));

        await publisher.CompleteAsync(
            123,
            "octo",
            "repo",
            check.Id,
            result,
            GitHubCheckConclusion.Neutral,
            CancellationToken.None);


        var create = handler.Requests[1];
        Assert.Equal(HttpMethod.Post, create.Method);
        Assert.Equal("/repos/octo/repo/check-runs", create.Path);
        Assert.Equal("Bearer test-token", create.Authorization);

        using (var body = JsonDocument.Parse(create.Body))
        {
            Assert.Equal(
                "ReviewBot",
                body.RootElement.GetProperty("name").GetString());

            Assert.Equal(
                reviewId.ToString("D"),
                body.RootElement.GetProperty("external_id").GetString());

            Assert.Equal(
                "in_progress",
                body.RootElement.GetProperty("status").GetString());
        }

        Assert.Equal(7, handler.Requests.Count);

        Assert.Equal(HttpMethod.Get, handler.Requests[3].Method);
        Assert.Equal(HttpMethod.Get, handler.Requests[5].Method);

        var firstUpdate = handler.Requests[4];
        var lastUpdate = handler.Requests[6];

        Assert.Equal(HttpMethod.Patch, firstUpdate.Method);
        Assert.Equal(
            "/repos/octo/repo/check-runs/456",
            firstUpdate.Path);

        using (var body = JsonDocument.Parse(firstUpdate.Body))
        {
            Assert.Equal(
                50,
                body.RootElement.GetProperty("output")
                    .GetProperty("annotations").GetArrayLength());

            Assert.False(
                body.RootElement.TryGetProperty("status", out _));
        }

        using (var body = JsonDocument.Parse(lastUpdate.Body))
        {
            Assert.Equal(
                1,
                body.RootElement.GetProperty("output")
                    .GetProperty("annotations").GetArrayLength());

            Assert.Equal(
                "completed",
                body.RootElement.GetProperty("status").GetString());

            Assert.Equal(
                "neutral",
                body.RootElement.GetProperty("conclusion").GetString());
        }
    }


    private sealed record SentRequest(
        HttpMethod Method,
        string Path,
        string? Authorization,
        string Body);

    private sealed class RecordingHandler : HttpMessageHandler
    {
        private string? _createdExternalId;
        public List<SentRequest> Requests { get; } = new();

        private bool _completed;

        public bool FailAfterFirstPatch { get; set; }
        public int AnnotationCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
    HttpRequestMessage request,
    CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);

            Requests.Add(new SentRequest(
                request.Method,
                request.RequestUri!.AbsolutePath,
                request.Headers.Authorization?.ToString(),
                body));

            if (request.Method == HttpMethod.Get)
            {
                if (request.RequestUri!.AbsolutePath ==
                    "/repos/octo/repo/check-runs/456")
                {
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(new
                        {
                            id = 456,
                            external_id = _createdExternalId,
                            status = _completed ? "completed" : "in_progress",
                            conclusion = _completed ? "neutral" : null,
                            output = new { annotations_count = AnnotationCount }
                        }))
                    };
                }

                var responseJson = _createdExternalId is null
                    ? """{"check_runs":[]}"""
                    : JsonSerializer.Serialize(new
                    {
                        check_runs = new[]
                        {
                new
                {
                    external_id = _createdExternalId,
                    id = 456,
                    html_url = "https://github.com/octo/repo/runs/456"
                }
                        }
                    });

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson)
                };
            }

            if (request.Method == HttpMethod.Post)
            {
                using var createBody = JsonDocument.Parse(body);
                _createdExternalId = createBody.RootElement
                    .GetProperty("external_id").GetString();

                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = new StringContent(
                        """
                {
                  "id": 456,
                  "html_url": "https://github.com/octo/repo/runs/456"
                }
                """)
                };
            }

            using (var updateBody = JsonDocument.Parse(body))
            {
                AnnotationCount += updateBody.RootElement
                    .GetProperty("output")
                    .GetProperty("annotations")
                    .GetArrayLength();

                if (updateBody.RootElement.TryGetProperty(
                        "status", out var status) &&
                    status.GetString() == "completed")
                {
                    _completed = true;
                }
            }

            if (FailAfterFirstPatch)
            {
                FailAfterFirstPatch = false;

                // GitHub isteği uyguladı; yanıt worker'a ulaşmadı.
                throw new HttpRequestException("Yanıt alınamadı.");
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{}")
            };
        }

        private sealed class StubClientFactory(
            HttpMessageHandler handler) : IHttpClientFactory
        {
            public HttpClient CreateClient(string name)
            {
                Assert.Equal("GitHubApi", name);

                return new HttpClient(handler, disposeHandler: false)
                {
                    BaseAddress = new Uri("https://api.github.com/")
                };
            }
        }

        private sealed class StubTokenProvider
            : IGitHubInstallationTokenProvider
        {
            public Task<string> GetTokenAsync(
                long installationId,
                CancellationToken cancellationToken)
            {
                Assert.Equal(123, installationId);
                return Task.FromResult("test-token");
            }
        }
    }

}
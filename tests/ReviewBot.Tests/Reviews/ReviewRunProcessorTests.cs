using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;
using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Reviews;

public sealed class ReviewRunProcessorTests
{
    private static readonly string HeadSha = new('a', 40);

    [Fact]
    public async Task Process_HappyPathPublishesThenCompletes()
    {
        var env = new Env();
        env.Analyzer.Result = id => TestData.Result(id, "completed", TestData.Finding("high"));

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.Completed, outcome);
        Assert.Equal(
            new[] { "start", "attach", "load", "prepare", "analyze", "stage", "complete-check", "comment", "complete-db" },
            env.Log);
        Assert.Equal(GitHubCheckConclusion.ActionRequired, env.CheckRuns.Conclusion);
        Assert.Equal("https://github.com/octo/repo/pull/7", env.CheckRuns.DetailsUrl);
        Assert.Contains(PullRequestSummaryBuilder.Marker(7), env.Comments.Body);
    }

    [Fact]
    public async Task Process_ResumesFromStagedResultWithoutReanalysis()
    {
        var env = new Env();
        env.Publication.Staged = TestData.Result(env.Leased.ReviewRunId);

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.Completed, outcome);
        Assert.DoesNotContain("prepare", env.Log);
        Assert.DoesNotContain("analyze", env.Log);
        Assert.Equal(GitHubCheckConclusion.Success, env.CheckRuns.Conclusion);
    }

    [Fact]
    public async Task Process_StaleHeadFailsWithoutRetryOrCheckRun()
    {
        var env = new Env();
        env.Context = env.Context with { CurrentPullRequestHeadSha = new string('c', 40) };

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.Failed, outcome);
        Assert.Equal("PR_HEAD_CHANGED", env.Queue.FailedCode);
        Assert.Null(env.Queue.NextAttempt);
        Assert.DoesNotContain("start", env.Log);
        Assert.False(env.CheckRuns.Failed);
    }

    [Fact]
    public async Task Process_TransientErrorSchedulesRetryWithBackoff()
    {
        var env = new Env();
        env.Analyzer.Error = new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable);

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.RetryScheduled, outcome);
        Assert.Equal("UPSTREAM_UNAVAILABLE", env.Queue.FailedCode);

        var delay = env.Queue.NextAttempt!.Value - env.Queue.FailedAt!.Value;
        Assert.InRange(delay, TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(15));
        Assert.False(env.CheckRuns.Failed);
    }

    [Fact]
    public async Task Process_LastAttemptFailsPermanentlyAndClosesCheckRun()
    {
        var env = new Env(attempt: 3);
        env.Analyzer.Error = new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable);

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.Failed, outcome);
        Assert.Null(env.Queue.NextAttempt);
        Assert.True(env.CheckRuns.Failed);
    }

    [Fact]
    public async Task Process_StopsWhenLeaseLostDuringAttach()
    {
        var env = new Env();
        env.CheckRunStore.Attach = false;

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.LeaseLost, outcome);
        Assert.DoesNotContain("prepare", env.Log);
        Assert.Null(env.Queue.FailedCode);
    }

    [Fact]
    public async Task Process_CommentPermissionErrorDoesNotFailReview()
    {
        var env = new Env();
        env.Comments.Error = new HttpRequestException("forbidden", null, HttpStatusCode.Forbidden);

        var outcome = await env.Processor().ProcessNextAsync(default);

        Assert.Equal(ReviewProcessingOutcome.Completed, outcome);
        Assert.Contains("complete-db", env.Log);
    }

    [Fact]
    public async Task Process_ReturnsIdleWhenQueueEmpty()
    {
        var env = new Env();
        env.Queue.Claimable = false;

        Assert.Equal(ReviewProcessingOutcome.Idle, await env.Processor().ProcessNextAsync(default));
        Assert.Empty(env.Log);
    }

    [Fact]
    public async Task Process_RecordsOutcomeFailureAndAnalysisMetrics()
    {
        var measurements = new List<(string Name, double Value, string Tags)>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == ReviewMetrics.MeterName)
                l.EnableMeasurementEvents(instrument);
        };

        void Capture(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            var text = string.Join(",", tags.ToArray().Select(tag => $"{tag.Key}={tag.Value}"));
            lock (measurements)
                measurements.Add((instrument.Name, value, text));
        }

        listener.SetMeasurementEventCallback<long>((i, v, t, _) => Capture(i, v, t));
        listener.SetMeasurementEventCallback<double>((i, v, t, _) => Capture(i, v, t));
        listener.Start();

        using var metrics = new ReviewMetrics();

        var ok = new Env();
        ok.Analyzer.Result = id => TestData.Result(id, "completed", TestData.Finding("high"));
        await ok.Processor(metrics).ProcessNextAsync(default);

        var failing = new Env();
        failing.Analyzer.Error = new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable);
        await failing.Processor(metrics).ProcessNextAsync(default);

        Assert.Contains(measurements, m => m.Name == "reviewbot.reviews.processed" && m.Tags == "outcome=Completed");
        Assert.Contains(measurements, m => m.Name == "reviewbot.reviews.processed" && m.Tags == "outcome=RetryScheduled");
        Assert.Contains(measurements, m => m.Name == "reviewbot.reviews.failures" &&
                                           m.Tags == "error_code=UPSTREAM_UNAVAILABLE,retryable=True");
        Assert.Contains(measurements, m => m.Name == "reviewbot.findings" && m.Tags == "severity=high");
        Assert.Contains(measurements, m => m.Name == "reviewbot.analysis.tokens" && m.Value == 10);
        Assert.Equal(2, measurements.Count(m => m.Name == "reviewbot.review.duration"));
    }

    private sealed class Env
    {
        public Env(int attempt = 1)
        {
            Leased = new LeasedReviewRun(
                Guid.NewGuid(), Guid.NewGuid(), HeadSha, Guid.NewGuid(),
                DateTime.UtcNow.AddMinutes(5), attempt, false);

            Context = new ReviewRunContext(
                Leased.ReviewRunId,
                123,
                new RepositoryReference("octo", "repo", "main"),
                new PullRequestReference(7, HeadSha, new string('b', 40), "dev"),
                HeadSha,
                null,
                null);

            Queue = new FakeQueue(this);
            CheckRuns = new FakeCheckRuns(Log);
            CheckRunStore = new FakeCheckRunStore(Log);
            Publication = new FakePublication(Log);
            Analyzer = new FakeAnalyzer(Log);
            Comments = new FakeComments(Log);
        }

        public List<string> Log { get; } = new();
        public LeasedReviewRun Leased { get; }
        public ReviewRunContext Context { get; set; }
        public FakeQueue Queue { get; }
        public FakeCheckRuns CheckRuns { get; }
        public FakeCheckRunStore CheckRunStore { get; }
        public FakePublication Publication { get; }
        public FakeAnalyzer Analyzer { get; }
        public FakeComments Comments { get; }

        public ReviewRunProcessor Processor(ReviewMetrics? metrics = null) =>
            new(
                Queue,
                new FakeContextStore(this),
                CheckRuns,
                CheckRunStore,
                new FakePreparation(Log),
                Analyzer,
                Publication,
                Comments,
                new FakeResultStore(Log),
                TimeProvider.System,
                new ReviewProcessingOptions
                {
                    AnalysisSettings = TestData.Settings(),
                    BaseRetryDelay = TimeSpan.FromSeconds(10),
                    MaxAttempts = 3
                },
                NullLogger<ReviewRunProcessor>.Instance,
                metrics);
    }

    private sealed class FakeQueue(Env env) : IReviewRunQueue
    {
        public bool Claimable { get; set; } = true;
        public string? FailedCode { get; private set; }
        public DateTime? FailedAt { get; private set; }
        public DateTime? NextAttempt { get; private set; }

        public Task<LeasedReviewRun?> TryClaimAsync(DateTime nowUtc, TimeSpan leaseDuration, CancellationToken ct) =>
            Task.FromResult(Claimable ? env.Leased : null);

        public Task<bool> TryRenewLeaseAsync(Guid id, Guid token, DateTime nowUtc, TimeSpan d, CancellationToken ct) =>
            Task.FromResult(true);

        public Task<bool> TryFailAsync(Guid id, Guid token, DateTime nowUtc, string errorCode,
            string errorMessage, DateTime? nextAttemptAtUtc, CancellationToken ct)
        {
            FailedCode = errorCode;
            FailedAt = nowUtc;
            NextAttempt = nextAttemptAtUtc;
            return Task.FromResult(true);
        }
    }

    private sealed class FakeContextStore(Env env) : IReviewRunContextStore
    {
        public Task<ReviewRunContext?> GetAsync(Guid id, CancellationToken ct) =>
            Task.FromResult<ReviewRunContext?>(env.Context);
    }

    private sealed class FakeCheckRuns(List<string> log) : IGitHubCheckRunPublisher
    {
        public GitHubCheckConclusion? Conclusion { get; private set; }
        public string? DetailsUrl { get; private set; }
        public bool Failed { get; private set; }

        public Task<GitHubCheckRunReference> StartAsync(long i, string o, string r, string sha, Guid id, CancellationToken ct)
        {
            log.Add("start");
            return Task.FromResult(new GitHubCheckRunReference(456, "https://github.com/octo/repo/runs/456"));
        }

        public Task CompleteAsync(long i, string o, string r, long checkRunId, ReviewResult result,
            GitHubCheckConclusion conclusion, CancellationToken ct, string? detailsUrl = null)
        {
            log.Add("complete-check");
            Conclusion = conclusion;
            DetailsUrl = detailsUrl;
            return Task.CompletedTask;
        }

        public Task FailAsync(long i, string o, string r, long checkRunId, Guid id, string code, CancellationToken ct)
        {
            Failed = true;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeCheckRunStore(List<string> log) : IReviewCheckRunStore
    {
        public bool Attach { get; set; } = true;

        public Task<bool> TryAttachAsync(Guid id, Guid token, long checkRunId, string url, DateTime now, CancellationToken ct)
        {
            log.Add("attach");
            return Task.FromResult(Attach);
        }
    }

    private sealed class FakePreparation(List<string> log) : IReviewPreparationCoordinator
    {
        public Task<PreparedReview?> PrepareAsync(LeasedReviewRun run, AnalysisSettings settings, CancellationToken ct)
        {
            log.Add("prepare");
            var request = TestData.Request(run.ReviewRunId, TestData.File());
            return Task.FromResult<PreparedReview?>(
                new PreparedReview(request, Array.Empty<PreparedReviewFile>(), Array.Empty<string>()));
        }
    }

    private sealed class FakeAnalyzer(List<string> log) : IReviewAnalyzer
    {
        public Func<Guid, ReviewResult> Result { get; set; } = id => TestData.Result(id);
        public Exception? Error { get; set; }

        public Task<ReviewResult> AnalyzeAsync(AnalysisRequest request, IReadOnlyList<string> warnings, CancellationToken ct)
        {
            log.Add("analyze");

            if (Error is not null)
                throw Error;

            return Task.FromResult(Result(request.ReviewId));
        }
    }

    private sealed class FakePublication(List<string> log) : IReviewPublicationStore
    {
        public ReviewResult? Staged { get; set; }

        public Task<bool> TryStageAsync(ReviewResult result, Guid token, DateTime now, CancellationToken ct)
        {
            log.Add("stage");
            Staged = result;
            return Task.FromResult(true);
        }

        public Task<ReviewResult?> LoadStagedAsync(Guid id, Guid token, DateTime now, CancellationToken ct)
        {
            log.Add("load");
            return Task.FromResult(Staged);
        }
    }

    private sealed class FakeComments(List<string> log) : IGitHubPullRequestCommentPublisher
    {
        public string? Body { get; private set; }
        public Exception? Error { get; set; }

        public Task UpsertAsync(long i, string o, string r, int pr, string marker, string body, CancellationToken ct)
        {
            log.Add("comment");

            if (Error is not null)
                throw Error;

            Body = body;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeResultStore(List<string> log) : IReviewResultStore
    {
        public Task<bool> TryCompleteAsync(ReviewResult result, Guid token, DateTime completedAtUtc, CancellationToken ct)
        {
            log.Add("complete-db");
            return Task.FromResult(true);
        }
    }
}

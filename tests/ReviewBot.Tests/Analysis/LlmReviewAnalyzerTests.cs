using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.Persistence;
using ReviewBot.Contracts;
using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Analysis;

public sealed class LlmReviewAnalyzerTests
{
    private sealed class StubPrompt : IReviewPromptProvider
    {
        public Task<ReviewPrompt> BuildAsync(AnalysisRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new ReviewPrompt("system", "p-test", "t-test"));
    }

    private sealed class ScriptedModel(params Func<AnalysisRequest, string>[] steps) : IReviewAnalysisModel
    {
        public List<AnalysisRequest> Requests { get; } = new();
        public List<string> Prompts { get; } = new();

        public Task<RawModelAnalysis> AnalyzeAsync(
            AnalysisRequest request, string systemPrompt, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            Prompts.Add(systemPrompt);

            var step = steps[Math.Min(Requests.Count - 1, steps.Length - 1)];
            return Task.FromResult(new RawModelAnalysis(step(request), "test-model", 10, 5, 7));
        }
    }

    private static LlmReviewAnalyzer Create(IReviewAnalysisModel model, int maxChunkChars = 24_000) =>
        new(new StubPrompt(), model, new ReviewResultValidator(TimeProvider.System),
            TimeProvider.System, new LlmAnalyzerOptions(maxChunkChars),
            NullLogger<LlmReviewAnalyzer>.Instance);

    [Fact]
    public async Task Analyze_ValidOutputProducesCompletedResult()
    {
        var model = new ScriptedModel(_ => TestData.ModelJson());
        var request = TestData.Request(null, TestData.File());

        var result = await Create(model).AnalyzeAsync(request, Array.Empty<string>(), default);

        Assert.Equal("completed", result.Status);
        Assert.Single(result.Findings);
        Assert.Equal("p-test", result.PromptVersion);
        Assert.Equal(request.ReviewId, result.ReviewId);
        Assert.Single(model.Requests);
    }

    [Fact]
    public async Task Analyze_RequestsOneRepairForBrokenJson()
    {
        var model = new ScriptedModel(_ => "{not json", _ => TestData.ModelJson());

        var result = await Create(model).AnalyzeAsync(
            TestData.Request(null, TestData.File()), Array.Empty<string>(), default);

        Assert.Equal(2, model.Requests.Count);
        Assert.Contains("Onarım", model.Prompts[1]);
        Assert.Single(result.Findings);
    }

    [Fact]
    public async Task Analyze_FailsAfterSecondBrokenOutput()
    {
        var model = new ScriptedModel(_ => "{not json");

        var error = await Assert.ThrowsAsync<ReviewAnalysisException>(() =>
            Create(model).AnalyzeAsync(
                TestData.Request(null, TestData.File()), Array.Empty<string>(), default));

        Assert.Equal("INVALID_MODEL_OUTPUT", error.ErrorCode);
        Assert.False(error.Retryable);
        Assert.Equal(2, model.Requests.Count);
    }

    [Fact]
    public async Task Analyze_RedactsSecretsBeforeModelCall()
    {
        var patch = "@@ -1,1 +1,2 @@\n context\n+var key = \"AKIAABCDEFGHIJKLMNOP\";";
        var model = new ScriptedModel(_ => """{"summary":"ok","findings":[]}""");

        var result = await Create(model).AnalyzeAsync(
            TestData.Request(null, TestData.File(patch: patch)), Array.Empty<string>(), default);

        Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", model.Requests[0].Files[0].Patch);
        Assert.Contains("SECRETS_REDACTED:1", result.Warnings);
        Assert.Equal("completed", result.Status);
    }

    [Fact]
    public async Task Analyze_TransientChunkFailureMakesResultPartial()
    {
        var calls = 0;
        var model = new ThrowingFirstModel(() => calls++ == 0);
        var request = TestData.Request(null, TestData.File("a.cs"), TestData.File("b.cs"));

        // Küçük chunk sınırı her dosyayı ayrı chunk'a koyar.
        var result = await Create(model, 1_000).AnalyzeAsync(
            request with { Files = request.Files.Select(f => f with { Context = new string(' ', 700) }).ToList() },
            Array.Empty<string>(), default);

        Assert.Equal("partial", result.Status);
        Assert.Contains(result.Warnings, w => w.StartsWith("CHUNK_FAILED:1/2:UPSTREAM_UNAVAILABLE"));
    }

    [Fact]
    public async Task Analyze_RethrowsWhenEveryChunkFails()
    {
        var model = new ThrowingFirstModel(() => true);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            Create(model).AnalyzeAsync(
                TestData.Request(null, TestData.File()), Array.Empty<string>(), default));
    }

    [Fact]
    public async Task Analyze_DoesNotCallModelWithoutFiles()
    {
        var model = new ScriptedModel(_ => throw new InvalidOperationException("çağrılmamalı"));

        var result = await Create(model).AnalyzeAsync(
            TestData.Request(), new[] { "NO_ANALYZABLE_FILES" }, default);

        Assert.Equal("partial", result.Status);
        Assert.Empty(result.Findings);
        Assert.Empty(model.Requests);
        Assert.Equal(result.ModelId, result.Usage.Model);
    }

    [Fact]
    public async Task MockAnalyzer_FlagsSqlConcatenationOnChangedLine()
    {
        var analyzer = new MockReviewAnalyzer(TimeProvider.System);
        var request = TestData.Request(null, TestData.File(), TestData.File("clean.cs",
            patch: "@@ -1,1 +1,2 @@\n context\n+var x = 1;"));

        var result = await analyzer.AnalyzeAsync(request, Array.Empty<string>(), default);

        var finding = Assert.Single(result.Findings);
        Assert.Equal("sql_injection", finding.Category);
        Assert.Equal(2, finding.StartLine);
        Assert.Equal("completed", result.Status);
        Assert.Equal(MockReviewAnalyzer.ModelId, result.Usage.Model);
    }

    [Fact]
    public async Task Analyze_RecordsEveryFilePieceAsChunkRow()
    {
        var calls = 0;
        var model = new ThrowingFirstModel(() => calls++ == 0);
        var store = new RecordingChunkStore();
        var request = TestData.Request(null, TestData.File("a.cs"), TestData.File("b.cs"));

        var analyzer = new LlmReviewAnalyzer(
            new StubPrompt(), model, new ReviewResultValidator(TimeProvider.System),
            TimeProvider.System, new LlmAnalyzerOptions(1_000),
            NullLogger<LlmReviewAnalyzer>.Instance, store);

        await analyzer.AnalyzeAsync(
            request with { Files = request.Files.Select(f => f with { Context = new string(' ', 700) }).ToList() },
            Array.Empty<string>(), default);

        Assert.Equal(2, store.Records.Count);
        Assert.All(store.Records, record => Assert.Equal(request.ReviewId, record.ReviewId));

        var failed = store.Records.Single(r => r.Record.FilePath == "a.cs").Record;
        Assert.False(failed.Succeeded);
        Assert.Equal("UPSTREAM_UNAVAILABLE", failed.ErrorCode);
        Assert.Equal(1, failed.Sequence);
        Assert.Equal(64, failed.InputSha256.Length);

        var ok = store.Records.Single(r => r.Record.FilePath == "b.cs").Record;
        Assert.True(ok.Succeeded);
        Assert.Null(ok.ErrorCode);
    }

    [Fact]
    public async Task Analyze_RecordsRepairAsRetryAndFailedOutputBeforeThrowing()
    {
        var store = new RecordingChunkStore();

        var repaired = new LlmReviewAnalyzer(
            new StubPrompt(), new ScriptedModel(_ => "{bad", _ => TestData.ModelJson()),
            new ReviewResultValidator(TimeProvider.System), TimeProvider.System,
            new LlmAnalyzerOptions(), NullLogger<LlmReviewAnalyzer>.Instance, store);

        await repaired.AnalyzeAsync(TestData.Request(null, TestData.File()), Array.Empty<string>(), default);
        Assert.Equal(1, Assert.Single(store.Records).Record.RetryCount);

        store.Records.Clear();

        var broken = new LlmReviewAnalyzer(
            new StubPrompt(), new ScriptedModel(_ => "{bad"),
            new ReviewResultValidator(TimeProvider.System), TimeProvider.System,
            new LlmAnalyzerOptions(), NullLogger<LlmReviewAnalyzer>.Instance, store);

        await Assert.ThrowsAsync<ReviewAnalysisException>(() =>
            broken.AnalyzeAsync(TestData.Request(null, TestData.File()), Array.Empty<string>(), default));

        Assert.Equal("INVALID_MODEL_OUTPUT", Assert.Single(store.Records).Record.ErrorCode);
    }

    private sealed class RecordingChunkStore : IAnalysisChunkStore
    {
        public List<(Guid ReviewId, AnalysisChunkRecord Record)> Records { get; } = new();

        public Task RecordAsync(Guid reviewRunId, IReadOnlyList<AnalysisChunkRecord> records, CancellationToken ct)
        {
            Records.AddRange(records.Select(record => (reviewRunId, record)));
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingFirstModel(Func<bool> shouldThrow) : IReviewAnalysisModel
    {
        public Task<RawModelAnalysis> AnalyzeAsync(
            AnalysisRequest request, string systemPrompt, CancellationToken cancellationToken)
        {
            if (shouldThrow())
                throw new HttpRequestException("down", null, HttpStatusCode.ServiceUnavailable);

            return Task.FromResult(new RawModelAnalysis(
                TestData.ModelJson(request.Files[0].Path), "test-model", 1, 1, 1));
        }
    }
}

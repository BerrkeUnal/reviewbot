using System.Diagnostics.Metrics;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

// Worker metrikleri (System.Diagnostics.Metrics). Exporter gerekmeden
// "dotnet-counters monitor --counters ReviewBot.Worker" ile izlenebilir;
// OpenTelemetry eklenirse aynı Meter adı kullanılır.
public sealed class ReviewMetrics : IDisposable
{
    public const string MeterName = "ReviewBot.Worker";

    private readonly Meter _meter;
    private readonly Counter<long> _processed;
    private readonly Histogram<double> _duration;
    private readonly Counter<long> _failures;
    private readonly Histogram<double> _analysisLatency;
    private readonly Counter<long> _tokens;
    private readonly Counter<long> _findings;

    public ReviewMetrics()
    {
        _meter = new Meter(MeterName);

        _processed = _meter.CreateCounter<long>(
            "reviewbot.reviews.processed", description: "Sonuçlanan iş sayısı (outcome etiketiyle).");
        _duration = _meter.CreateHistogram<double>(
            "reviewbot.review.duration", unit: "ms", description: "Claim'den sonuca kadar süre.");
        _failures = _meter.CreateCounter<long>(
            "reviewbot.reviews.failures", description: "Hata sayısı (error_code, retryable).");
        _analysisLatency = _meter.CreateHistogram<double>(
            "reviewbot.analysis.latency", unit: "ms", description: "LLM/provider toplam gecikmesi.");
        _tokens = _meter.CreateCounter<long>(
            "reviewbot.analysis.tokens", description: "Token kullanımı (direction: input/output).");
        _findings = _meter.CreateCounter<long>(
            "reviewbot.findings", description: "Üretilen bulgu sayısı (severity).");
    }

    public void ReviewFinished(ReviewProcessingOutcome outcome, TimeSpan elapsed)
    {
        var tag = new KeyValuePair<string, object?>("outcome", outcome.ToString());
        _processed.Add(1, tag);
        _duration.Record(elapsed.TotalMilliseconds, tag);
    }

    public void ReviewFailed(ReviewFailure failure) =>
        _failures.Add(
            1,
            new KeyValuePair<string, object?>("error_code", failure.ErrorCode),
            new KeyValuePair<string, object?>("retryable", failure.Retryable));

    public void Analyzed(ReviewResult result)
    {
        if (result.Usage.LatencyMs is { } latency)
            _analysisLatency.Record(latency);

        if (result.Usage.InputTokens is { } input)
            _tokens.Add(input, new KeyValuePair<string, object?>("direction", "input"));

        if (result.Usage.OutputTokens is { } output)
            _tokens.Add(output, new KeyValuePair<string, object?>("direction", "output"));

        foreach (var finding in result.Findings)
            _findings.Add(1, new KeyValuePair<string, object?>("severity", finding.Severity));
    }

    public void Dispose() => _meter.Dispose();
}

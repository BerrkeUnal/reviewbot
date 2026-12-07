using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

public sealed record RawModelAnalysis(
    string Content,
    string ModelId,
    int? InputTokens,
    int? OutputTokens,
    long LatencyMs);

public interface IReviewAnalysisModel
{
    Task<RawModelAnalysis> AnalyzeAsync(
        AnalysisRequest request,
        string systemPrompt,
        CancellationToken cancellationToken);
}
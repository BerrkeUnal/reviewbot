using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

public sealed record ReviewPrompt(
    string Text,
    string PromptVersion,
    string TaxonomyVersion);

public interface IReviewPromptProvider
{
    Task<ReviewPrompt> BuildAsync(
        AnalysisRequest request,
        CancellationToken cancellationToken);
}
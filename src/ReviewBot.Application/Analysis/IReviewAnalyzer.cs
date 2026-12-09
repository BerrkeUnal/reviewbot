using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

// Worker yalnızca bu arayüzü bilir: mock, Ollama veya OpenAI
// sağlayıcısı contract değişmeden takılabilir.
public interface IReviewAnalyzer
{
    Task<ReviewResult> AnalyzeAsync(
        AnalysisRequest request,
        IReadOnlyList<string> preparationWarnings,
        CancellationToken cancellationToken);
}

public sealed class ReviewAnalysisException : Exception
{
    public ReviewAnalysisException(
        string errorCode,
        bool retryable,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        Retryable = retryable;
    }

    public string ErrorCode { get; }
    public bool Retryable { get; }
}

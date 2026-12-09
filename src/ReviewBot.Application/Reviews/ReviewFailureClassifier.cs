using System.Net;
using System.Text.Json;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.GitHub;

namespace ReviewBot.Application.Reviews;

public sealed record ReviewFailure(string ErrorCode, bool Retryable);

// Rapordaki retry matrisi:
// 401/403 -> retry yok, 400/404/422 -> retry yok,
// 408/429/5xx ve ağ/timeout hataları -> backoff ile tekrar.
public static class ReviewFailureClassifier
{
    public static ReviewFailure Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);

        return error switch
        {
            ReviewAnalysisException analysis =>
                new(analysis.ErrorCode, analysis.Retryable),

            GitHubPullRequestReadException { ErrorCode:
                "PR_HEAD_CHANGED" or "PR_NOT_OPEN" or "PR_DRAFT" } read =>
                new(read.ErrorCode, false),

            GitHubPullRequestReadException read =>
                new(read.ErrorCode, true),

            HttpRequestException http => ClassifyHttp(http.StatusCode),

            // HttpClient zaman aşımı TaskCanceledException olarak gelir.
            TimeoutException or TaskCanceledException =>
                new("TIMEOUT", true),

            FileNotFoundException => new("CONFIGURATION_ERROR", false),

            JsonException => new("INVALID_UPSTREAM_RESPONSE", true),

            ArgumentException => new("INPUT_REJECTED", false),

            InvalidOperationException => new("PROCESSING_ERROR", false),

            _ => new("UNEXPECTED_ERROR", false)
        };
    }

    private static ReviewFailure ClassifyHttp(HttpStatusCode? status) =>
        status switch
        {
            null => new("NETWORK_ERROR", true),
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden =>
                new("AUTH_FAILED", false),
            HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests =>
                new("UPSTREAM_RATE_LIMITED", true),
            >= HttpStatusCode.InternalServerError =>
                new("UPSTREAM_UNAVAILABLE", true),
            _ => new("INPUT_REJECTED", false)
        };
}

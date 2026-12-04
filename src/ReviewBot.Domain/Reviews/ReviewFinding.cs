namespace ReviewBot.Domain.Reviews;

public sealed class ReviewFinding
{
    public Guid Id { get; set; }
    public Guid ReviewRunId { get; set; }

    public string Category { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string? CweId { get; set; }

    public string FilePath { get; set; } = string.Empty;
    public int StartLine { get; set; }
    public int EndLine { get; set; }

    public string Title { get; set; } = string.Empty;
    public string Explanation { get; set; } = string.Empty;
    public string Recommendation { get; set; } = string.Empty;
    public double Confidence { get; set; }
    public string Evidence { get; set; } = string.Empty;

    public string? FeedbackLabel { get; set; }
    public string? FeedbackReason { get; set; }
    public DateTime? FeedbackUpdatedAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}
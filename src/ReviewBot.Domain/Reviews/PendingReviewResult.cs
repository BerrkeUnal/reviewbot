namespace ReviewBot.Domain.Reviews;

public sealed class PendingReviewResult
{
    public Guid ReviewRunId { get; set; }
    public string ResultJson { get; set; } = string.Empty;
    public string ResultSha256 { get; set; } = string.Empty;
    public DateTime CreatedAtUtc { get; set; }
}
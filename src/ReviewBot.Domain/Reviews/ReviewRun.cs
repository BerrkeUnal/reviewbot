namespace ReviewBot.Domain.Reviews;

public sealed class ReviewRun
{
    public Guid Id { get; set; }
    public Guid PullRequestId { get; set; }
    public string HeadSha { get; set; } = string.Empty;

    public ReviewStatus Status { get; set; } = ReviewStatus.Queued;
    public ReviewStage Stage { get; set; } = ReviewStage.None;

    public int AttemptCount { get; set; }
    public bool Retryable { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }

    public Guid? LeaseToken { get; set; }
    public DateTime? LeaseExpiresAtUtc { get; set; }
    public DateTime? LastHeartbeatAtUtc { get; set; }
    public string? Summary { get; set; }
    public string? Conclusion { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }

    public string? ModelId { get; set; }
    public string? PromptVersion { get; set; }
    public string? TaxonomyVersion { get; set; }

    public long? CheckRunId { get; set; }
    public string? CheckRunUrl { get; set; }

    public int? InputTokens { get; set; }
    public int? OutputTokens { get; set; }
    public long? LatencyMs { get; set; }
    public string? UsageMeasurementNote { get; set; }
    public string? WarningsJson { get; set; } = "[]";
    public DateTime? ResultRunAtUtc { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
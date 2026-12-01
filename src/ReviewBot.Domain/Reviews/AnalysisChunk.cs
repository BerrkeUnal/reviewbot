namespace ReviewBot.Domain.Reviews;

public enum ChunkStatus
{
    Queued,
    Running,
    Completed,
    Failed,
    Skipped
}

public sealed class AnalysisChunk
{
    public Guid Id { get; set; }
    public Guid ReviewFileId { get; set; }

    public int Sequence { get; set; }
    public string InputSha256 { get; set; } = string.Empty;

    public ChunkStatus Status { get; set; } = ChunkStatus.Queued;
    public int RetryCount { get; set; }
    public string? ErrorCode { get; set; }

    public DateTime? StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
}
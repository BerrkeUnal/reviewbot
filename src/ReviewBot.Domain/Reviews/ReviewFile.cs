namespace ReviewBot.Domain.Reviews;

public sealed class ReviewFile
{
    public Guid Id { get; set; }
    public Guid ReviewRunId { get; set; }

    public string Path { get; set; } = string.Empty;
    public string Language { get; set; } = string.Empty;
    public string? PatchSha256 { get; set; }
    public string ChangedLinesJson { get; set; } = "[]";

    public int Additions { get; set; }
    public int Deletions { get; set; }

    public bool IsSkipped { get; set; }
    public string? SkipReason { get; set; }
}
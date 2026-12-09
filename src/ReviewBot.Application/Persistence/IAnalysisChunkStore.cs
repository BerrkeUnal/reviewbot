namespace ReviewBot.Application.Persistence;

// Bir dosyanın tek bir analiz parçası. Sequence aynı dosyanın
// kaçıncı parçası olduğunu gösterir (1'den başlar).
public sealed record AnalysisChunkRecord(
    string FilePath,
    int Sequence,
    string InputSha256,
    bool Succeeded,
    int RetryCount,
    string? ErrorCode,
    DateTime StartedAtUtc,
    DateTime CompletedAtUtc);

// analysis_chunks tablosuna chunk sonuçlarını yazar.
public interface IAnalysisChunkStore
{
    Task RecordAsync(
        Guid reviewRunId,
        IReadOnlyList<AnalysisChunkRecord> records,
        CancellationToken cancellationToken);
}

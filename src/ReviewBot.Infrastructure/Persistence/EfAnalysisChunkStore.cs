using Microsoft.EntityFrameworkCore;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.Reviews;

namespace ReviewBot.Infrastructure.Persistence;

// Chunk sonuçlarını analysis_chunks tablosuna yazar. Dosya yolu, aynı
// incelemenin review_files satırına eşlenir. Retry'da review_files
// yeniden yazıldığında eski chunk satırları cascade ile silinir; aynı
// deneme içinde (ReviewFileId, Sequence) tekrar gelirse güncellenir.
public sealed class EfAnalysisChunkStore(
    IDbContextFactory<ReviewBotDbContext> dbContextFactory)
    : IAnalysisChunkStore
{
    public async Task RecordAsync(
        Guid reviewRunId,
        IReadOnlyList<AnalysisChunkRecord> records,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(records);

        if (records.Count == 0)
            return;

        await using var db =
            await dbContextFactory.CreateDbContextAsync(cancellationToken);

        var paths = records.Select(record => record.FilePath).Distinct().ToList();

        var fileIds = await db.ReviewFiles
            .Where(file => file.ReviewRunId == reviewRunId && paths.Contains(file.Path))
            .Select(file => new { file.Id, file.Path })
            .ToDictionaryAsync(file => file.Path, file => file.Id, StringComparer.Ordinal, cancellationToken);

        var ids = fileIds.Values.ToList();

        var existing = await db.AnalysisChunks
            .Where(chunk => ids.Contains(chunk.ReviewFileId))
            .ToListAsync(cancellationToken);

        foreach (var record in records)
        {
            if (!fileIds.TryGetValue(record.FilePath, out var fileId))
                continue;

            var chunk = existing.FirstOrDefault(row =>
                row.ReviewFileId == fileId && row.Sequence == record.Sequence);

            if (chunk is null)
            {
                chunk = new AnalysisChunk
                {
                    Id = Guid.NewGuid(),
                    ReviewFileId = fileId,
                    Sequence = record.Sequence
                };

                db.AnalysisChunks.Add(chunk);
            }

            chunk.InputSha256 = record.InputSha256;
            chunk.Status = record.Succeeded ? ChunkStatus.Completed : ChunkStatus.Failed;
            chunk.RetryCount = record.RetryCount;
            chunk.ErrorCode = record.ErrorCode;
            chunk.StartedAtUtc = record.StartedAtUtc;
            chunk.CompletedAtUtc = record.CompletedAtUtc;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

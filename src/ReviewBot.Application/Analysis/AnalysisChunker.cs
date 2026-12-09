using System.Text;
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

// Büyük PR'ları LLM'e parça parça göndermek için AnalysisRequest'i böler.
// Dosyalar diff hunk sınırlarında kesilir; her parça kendi gerçek satır
// haritasını (ChangedLines) taşır, bu yüzden satır doğrulaması bozulmaz.
public static class AnalysisChunker
{
    public static IReadOnlyList<AnalysisRequest> Split(
        AnalysisRequest request,
        int maxChunkChars)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (maxChunkChars < 1_000)
            throw new ArgumentOutOfRangeException(nameof(maxChunkChars));

        // Yalnızca silme içeren hunk parçaları modele gönderilmez:
        // bulgu sadece eklenen satırlara bağlanabilir.
        var pieces = request.Files
            .SelectMany(file => SplitFile(file, maxChunkChars))
            .Where(piece => piece.ChangedLines.Count > 0)
            .ToList();

        if (pieces.Count == 0)
            return new[] { request };

        var chunks = new List<AnalysisRequest>();
        var current = new List<ChangedFile>();
        var currentSize = 0;

        foreach (var piece in pieces)
        {
            var size = Size(piece);

            // Aynı dosyanın iki parçası aynı chunk'a konmaz: doğrulayıcı
            // dosyayı yoluna göre tekil olarak arar.
            var samePathInChunk = current.Any(file =>
                string.Equals(file.Path, piece.Path, StringComparison.Ordinal));

            if (current.Count > 0 &&
                (currentSize + size > maxChunkChars || samePathInChunk))
            {
                chunks.Add(request with { Files = current });
                current = new List<ChangedFile>();
                currentSize = 0;
            }

            current.Add(piece);
            currentSize += size;
        }

        if (current.Count > 0)
            chunks.Add(request with { Files = current });

        return chunks;
    }

    private static IEnumerable<ChangedFile> SplitFile(
        ChangedFile file,
        int maxChunkChars)
    {
        if (string.IsNullOrEmpty(file.Patch) || Size(file) <= maxChunkChars)
        {
            yield return file;
            yield break;
        }

        var hunks = SplitHunks(file.Patch);
        var builder = new StringBuilder();

        foreach (var hunk in hunks)
        {
            if (builder.Length > 0 &&
                builder.Length + hunk.Length > maxChunkChars)
            {
                yield return CreatePiece(file, builder.ToString());
                builder.Clear();
            }

            // Tek başına sınırı aşan hunk bölünmez; satır haritasını
            // korumak, boyut sınırından önemlidir.
            builder.Append(hunk);
        }

        if (builder.Length > 0)
            yield return CreatePiece(file, builder.ToString());
    }

    private static ChangedFile CreatePiece(ChangedFile file, string patch)
    {
        patch = patch.TrimEnd('\n');

        var changedLines = UnifiedDiffParser
            .GetAddedLineNumbers(patch)
            .Where(line => file.ChangedLines.Contains(line))
            .ToList();

        return file with { Patch = patch, ChangedLines = changedLines };
    }

    private static List<string> SplitHunks(string patch)
    {
        var hunks = new List<string>();
        var builder = new StringBuilder();

        foreach (var line in patch.Split('\n'))
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal) &&
                builder.Length > 0)
            {
                hunks.Add(builder.ToString());
                builder.Clear();
            }

            builder.Append(line).Append('\n');
        }

        if (builder.Length > 0)
            hunks.Add(builder.ToString());

        return hunks;
    }

    private static int Size(ChangedFile file) =>
        (file.Patch?.Length ?? 0) + (file.Context?.Length ?? 0) + file.Path.Length;
}

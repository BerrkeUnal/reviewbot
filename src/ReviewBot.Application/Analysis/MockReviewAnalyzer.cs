using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

// Gate 1 (Mock Integration): LLM olmadan uçtan uca hattı çalıştırır.
// Deterministiktir; yalnızca açıkça "mock" sağlayıcı seçildiğinde kullanılır.
// Eklenen satırda bilinen bir SQL birleştirme deseni görürse tek bir
// örnek bulgu üretir; aksi hâlde temiz sonuç döner.
public sealed class MockReviewAnalyzer(TimeProvider timeProvider) : IReviewAnalyzer
{
    public const string ModelId = "mock-analyzer";

    public Task<ReviewResult> AnalyzeAsync(
        AnalysisRequest request,
        IReadOnlyList<string> preparationWarnings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(preparationWarnings);
        cancellationToken.ThrowIfCancellationRequested();

        if (request.Files.Count == 0)
        {
            return Task.FromResult(LlmReviewAnalyzer.NotAnalyzedResult(
                request.ReviewId, preparationWarnings, timeProvider));
        }

        var findings = new List<Finding>();

        if (request.AnalysisConfig.Categories.Contains("sql_injection"))
        {
            foreach (var file in request.Files)
            {
                var hit = FindSqlConcatenation(file);

                if (hit is null)
                    continue;

                findings.Add(new Finding(
                    Guid.NewGuid(),
                    "sql_injection",
                    "high",
                    "CWE-89",
                    file.Path,
                    hit.Value.Line,
                    hit.Value.Line,
                    "Kullanıcı girdisi SQL sorgusuna birleştiriliyor (mock)",
                    "Mock analyzer, SQL metnine değişken birleştirildiğini tespit etti.",
                    "Parametreli sorgu kullanın.",
                    0.9,
                    hit.Value.Evidence));

                if (findings.Count >= request.AnalysisConfig.MaxFindings)
                    break;
            }
        }

        var warnings = preparationWarnings.ToList();

        return Task.FromResult(new ReviewResult(
            request.ReviewId,
            warnings.Count > 0 ? "partial" : "completed",
            findings.Count == 0
                ? "Mock analiz: bulgu yok."
                : $"Mock analiz: {findings.Count} bulgu.",
            findings,
            new ReviewUsage(ModelId, 0, 0, 0, "Mock analyzer; gerçek model çağrılmadı."),
            warnings,
            ModelId,
            "mock",
            "mock",
            timeProvider.GetUtcNow()));
    }

    private static (int Line, string Evidence)? FindSqlConcatenation(ChangedFile file)
    {
        if (string.IsNullOrEmpty(file.Patch))
            return null;

        var newLine = 0;

        foreach (var line in file.Patch.Split('\n'))
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                var plus = line.IndexOf('+');
                var end = line.IndexOfAny(new[] { ',', ' ' }, plus);

                newLine = plus > 0 && end > plus &&
                          int.TryParse(line[(plus + 1)..end], out var start)
                    ? start
                    : 0;

                continue;
            }

            if (newLine == 0 || line.StartsWith('-') || line.StartsWith('\\'))
                continue;

            if (line.StartsWith('+') &&
                file.ChangedLines.Contains(newLine) &&
                line.Contains("SELECT", StringComparison.OrdinalIgnoreCase) &&
                line.Contains('+', StringComparison.Ordinal) &&
                line.IndexOf('+', 1) > 0)
            {
                return (newLine, line[1..].Trim());
            }

            newLine++;
        }

        return null;
    }
}

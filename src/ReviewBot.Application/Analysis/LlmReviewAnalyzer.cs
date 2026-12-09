using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ReviewBot.Application.Persistence;
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

public sealed record LlmAnalyzerOptions(int MaxChunkChars = 24_000);

// Prompt + model + doğrulama hattı:
// secret maskele -> chunk'la -> her chunk'ı modele gönder ->
// doğrula (bozuk JSON'da bir kez onarım iste) -> sonuçları birleştir.
public sealed class LlmReviewAnalyzer(
    IReviewPromptProvider promptProvider,
    IReviewAnalysisModel model,
    ReviewResultValidator validator,
    TimeProvider timeProvider,
    LlmAnalyzerOptions options,
    ILogger<LlmReviewAnalyzer> logger,
    IAnalysisChunkStore? chunkStore = null) : IReviewAnalyzer
{
    private const string RepairInstruction =
        "\n\n## Onarım\nÖnceki yanıtın geçerli JSON değildi veya şemaya " +
        "uymuyordu. Yalnızca şemaya uyan tek bir JSON nesnesi döndür.";

    public async Task<ReviewResult> AnalyzeAsync(
        AnalysisRequest request,
        IReadOnlyList<string> preparationWarnings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(preparationWarnings);

        if (request.Files.Count == 0)
        {
            return NotAnalyzedResult(
                request.ReviewId, preparationWarnings, timeProvider);
        }

        var (redacted, redactionCount) = SecretRedactor.Redact(request);
        var warnings = preparationWarnings.ToList();

        if (redactionCount > 0)
            warnings.Add($"SECRETS_REDACTED:{redactionCount}");

        // Prompt tüm PR'ın dil profilleriyle bir kez kurulur; her chunk
        // aynı promptVersion ile analiz edilir.
        var prompt = await promptProvider.BuildAsync(
            redacted, cancellationToken);

        var chunks = AnalysisChunker.Split(redacted, options.MaxChunkChars);
        var chunkResults = new List<ReviewResult>();
        var sequences = new Dictionary<string, int>(StringComparer.Ordinal);
        Exception? lastTransient = null;

        for (var index = 0; index < chunks.Count; index++)
        {
            var startedAt = timeProvider.GetUtcNow().UtcDateTime;

            ReviewResult? result = null;
            var repaired = false;
            Exception? error = null;

            try
            {
                (result, repaired) = await AnalyzeChunkAsync(
                    chunks[index], prompt, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                error = exception;
            }

            // Kayıt try dışında: DB hatası chunk hatası gibi yutulmaz.
            if (error is null)
            {
                await RecordChunkAsync(
                    chunks[index], sequences, startedAt, true,
                    repaired ? 1 : 0, null, cancellationToken);

                chunkResults.Add(result!);
                continue;
            }

            var failure = ReviewFailureClassifier.Classify(error);

            await RecordChunkAsync(
                chunks[index], sequences, startedAt, false,
                0, failure.ErrorCode, cancellationToken);

            if (!failure.Retryable)
                ExceptionDispatchInfo.Throw(error);

            // Rapordaki kural: timeout/rate-limit bir chunk'ı düşürür,
            // inceleme uyarıyla kısmi tamamlanır.
            lastTransient = error;
            warnings.Add($"CHUNK_FAILED:{index + 1}/{chunks.Count}:{failure.ErrorCode}");

            logger.LogWarning(
                "Chunk {Chunk}/{Total} analiz edilemedi: {ErrorCode}",
                index + 1, chunks.Count, failure.ErrorCode);
        }

        if (chunkResults.Count == 0)
        {
            // Hiçbir chunk tamamlanmadıysa iş seviyesinde retry yapılır.
            ExceptionDispatchInfo.Throw(lastTransient!);
        }

        if (chunks.Count > 1)
            warnings.Add($"ANALYZED_IN_CHUNKS:{chunks.Count}");

        // Maskeleme ve chunk bilgisi eksik analiz anlamına gelmez;
        // partial yalnızca atlanan dosya, düşen chunk veya kırpma içindir.
        return Merge(
            request,
            chunkResults,
            warnings,
            prompt,
            forcePartial: chunkResults.Count < chunks.Count ||
                          preparationWarnings.Count > 0);
    }

    // Her dosya parçası analysis_chunks'a bir satır olarak yazılır.
    private async Task RecordChunkAsync(
        AnalysisRequest chunk,
        Dictionary<string, int> sequences,
        DateTime startedAt,
        bool succeeded,
        int retryCount,
        string? errorCode,
        CancellationToken cancellationToken)
    {
        var completedAt = timeProvider.GetUtcNow().UtcDateTime;
        var records = new List<AnalysisChunkRecord>();

        foreach (var file in chunk.Files)
        {
            var sequence = sequences.GetValueOrDefault(file.Path) + 1;
            sequences[file.Path] = sequence;

            records.Add(new AnalysisChunkRecord(
                file.Path,
                sequence,
                Convert.ToHexString(SHA256.HashData(
                    Encoding.UTF8.GetBytes(file.Patch ?? string.Empty))).ToLowerInvariant(),
                succeeded,
                retryCount,
                errorCode,
                startedAt,
                completedAt));
        }

        if (chunkStore is not null)
            await chunkStore.RecordAsync(chunk.ReviewId, records, cancellationToken);
    }

    private async Task<(ReviewResult Result, bool Repaired)> AnalyzeChunkAsync(
        AnalysisRequest chunk,
        ReviewPrompt prompt,
        CancellationToken cancellationToken)
    {
        var raw = await model.AnalyzeAsync(
            chunk, prompt.Text, cancellationToken);

        try
        {
            return (validator.Validate(
                chunk, raw, prompt.PromptVersion, prompt.TaxonomyVersion), false);
        }
        catch (Exception first) when (first is JsonException or InvalidOperationException)
        {
            logger.LogWarning(
                "Model çıktısı doğrulanamadı; bir kez onarım isteniyor.");

            var repaired = await model.AnalyzeAsync(
                chunk, prompt.Text + RepairInstruction, cancellationToken);

            try
            {
                return (validator.Validate(
                    chunk, repaired, prompt.PromptVersion, prompt.TaxonomyVersion), true);
            }
            catch (Exception second) when (second is JsonException or InvalidOperationException)
            {
                throw new ReviewAnalysisException(
                    "INVALID_MODEL_OUTPUT",
                    retryable: false,
                    "Model çıktısı onarım sonrasında da doğrulanamadı.",
                    second);
            }
        }
    }

    private ReviewResult Merge(
        AnalysisRequest request,
        IReadOnlyList<ReviewResult> chunkResults,
        List<string> warnings,
        ReviewPrompt prompt,
        bool forcePartial)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var findings = new List<Finding>();

        foreach (var finding in chunkResults.SelectMany(result => result.Findings))
        {
            var key = string.Join(
                '\u001f',
                finding.Category,
                finding.FilePath,
                finding.StartLine.ToString(),
                finding.EndLine.ToString(),
                finding.Evidence.Trim());

            if (seen.Add(key))
                findings.Add(finding);
        }

        foreach (var warning in chunkResults.SelectMany(result => result.Warnings))
        {
            if (!warnings.Contains(warning, StringComparer.Ordinal))
                warnings.Add(warning);
        }

        var maxFindings = request.AnalysisConfig.MaxFindings;
        var truncated = findings.Count > maxFindings;

        if (truncated)
        {
            // Önce en yüksek önem ve güvene sahip bulgular kalır.
            findings = findings
                .OrderBy(finding => SeverityRank(finding.Severity))
                .ThenByDescending(finding => finding.Confidence)
                .Take(maxFindings)
                .ToList();

            warnings.Add("Bulgu sayısı MaxFindings sınırına indirildi.");
        }

        var partial = forcePartial ||
                      truncated ||
                      chunkResults.Any(result => result.Status == "partial");

        var summary = chunkResults.Count == 1
            ? chunkResults[0].Summary
            : string.Join(
                " ",
                chunkResults
                    .Select(result => result.Summary.Trim())
                    .Where(text => text.Length > 0)
                    .Distinct(StringComparer.Ordinal));

        if (summary.Length > 4_000)
            summary = summary[..4_000];

        var first = chunkResults[0];

        return new ReviewResult(
            request.ReviewId,
            partial ? "partial" : "completed",
            string.IsNullOrWhiteSpace(summary) ? "İnceleme tamamlandı." : summary,
            findings,
            new ReviewUsage(
                first.ModelId,
                SumOrNull(chunkResults.Select(result => result.Usage.InputTokens)),
                SumOrNull(chunkResults.Select(result => result.Usage.OutputTokens)),
                chunkResults.Sum(result => result.Usage.LatencyMs ?? 0),
                chunkResults.Count > 1 ? $"chunks={chunkResults.Count}" : null),
            warnings,
            first.ModelId,
            prompt.PromptVersion,
            prompt.TaxonomyVersion,
            timeProvider.GetUtcNow());
    }

    internal static ReviewResult NotAnalyzedResult(
        Guid reviewId,
        IReadOnlyList<string> preparationWarnings,
        TimeProvider timeProvider)
    {
        // Analiz edilecek dosya yoksa model çağrılmaz. Hazırlıkta atlanan
        // dosya uyarısı varsa sonuç partial olur (contract kuralı).
        var warnings = preparationWarnings.Count > 0
            ? preparationWarnings.ToList()
            : new List<string> { "NO_ANALYZABLE_FILES" };

        return new ReviewResult(
            reviewId,
            "partial",
            "Desteklenen dilde analiz edilebilir değişiklik bulunamadı.",
            Array.Empty<Finding>(),
            new ReviewUsage("not-run", 0, 0, 0, "Model çağrılmadı."),
            warnings,
            "not-run",
            "not-run",
            "not-run",
            timeProvider.GetUtcNow());
    }

    private static int SeverityRank(string severity) =>
        severity switch
        {
            "critical" => 0,
            "high" => 1,
            "medium" => 2,
            "low" => 3,
            _ => 4
        };

    private static int? SumOrNull(IEnumerable<int?> values)
    {
        var total = 0;

        foreach (var value in values)
        {
            if (value is null)
                return null;

            total += value.Value;
        }

        return total;
    }
}

using System.Text.Json;
using System.Text.RegularExpressions;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

public sealed class ReviewResultValidator(TimeProvider timeProvider)
{
    private static readonly HashSet<string> Severities =
        new(StringComparer.Ordinal)
        {
            "critical", "high", "medium", "low", "info"
        };

    private static readonly Regex CwePattern =
        new(@"^CWE-[1-9][0-9]*$", RegexOptions.Compiled);

    public ReviewResult Validate(
        AnalysisRequest request,
        RawModelAnalysis raw,
        string promptVersion,
        string taxonomyVersion,
        IReadOnlyList<string>? preparationWarnings = null)
    {
        if (request.AnalysisConfig.Categories.Count == 0)
            throw new ArgumentException(
                "Analiz kategorileri boş olamaz.", nameof(request));

        if (request.AnalysisConfig.MinConfidence is < 0 or > 1)
            throw new ArgumentException(
                "MinConfidence 0 ile 1 arasında olmalıdır.",
                nameof(request));

        if (request.AnalysisConfig.MaxFindings < 0)
            throw new ArgumentException(
                "MaxFindings negatif olamaz.", nameof(request));

        using var document = JsonDocument.Parse(raw.Content);
        var root = document.RootElement;

        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(
                "Model sonucu JSON nesnesi olmalıdır.");

        var summary = ReadString(root, "summary");

        if (string.IsNullOrWhiteSpace(summary) ||
            !root.TryGetProperty("findings", out var items) ||
            items.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "Model sonucunda summary veya findings geçersiz.");
        }

        var warnings = preparationWarnings?.ToList() ?? new List<string>();
        var findings = new List<Finding>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var invalidCount = 0;
        var filteredByConfidence = 0;

        var index = 0;

        foreach (var item in items.EnumerateArray())
        {
            index++;

            if (!TryCreateFinding(
                    item, request, out var finding, out var reason))
            {
                if (request.AnalysisConfig.StrictMode)
                {
                    throw new InvalidOperationException(
                        $"Model bulgusu {index} geçersiz: {reason}");
                }

                invalidCount++;
                continue;
            }

            if (finding.Confidence <
                request.AnalysisConfig.MinConfidence)
            {
                filteredByConfidence++;
                continue;
            }

            var duplicateKey = string.Join(
                '\u001f',
                finding.Category,
                finding.FilePath,
                finding.StartLine.ToString(),
                finding.EndLine.ToString(),
                finding.Evidence.Trim());

            if (seen.Add(duplicateKey))
                findings.Add(finding);
        }

        if (invalidCount > 0)
            warnings.Add($"Geçersiz konum veya alan nedeniyle " +
                         $"{invalidCount} bulgu çıkarıldı.");

        if (filteredByConfidence > 0)
            warnings.Add($"Güven eşiğinin altında kalan " +
                         $"{filteredByConfidence} bulgu çıkarıldı.");

        var truncated = findings.Count >
                        request.AnalysisConfig.MaxFindings;

        if (truncated)
        {
            findings = findings
                .Take(request.AnalysisConfig.MaxFindings)
                .ToList();

            warnings.Add("Bulgu sayısı MaxFindings sınırına indirildi.");
        }

        // Geçersiz bulgu veya hazırlıkta atlanan dosya varsa
        // sonuç eksiksiz bir inceleme gibi gösterilmez.
        var partial = invalidCount > 0 ||
                      truncated ||
                      (preparationWarnings?.Count > 0);

        return new ReviewResult(
            request.ReviewId,
            partial ? "partial" : "completed",
            summary.Trim(),
            findings,
            new ReviewUsage(
                raw.ModelId,
                raw.InputTokens,
                raw.OutputTokens,
                raw.LatencyMs,
                null),
            warnings,
            raw.ModelId,
            promptVersion,
            taxonomyVersion,
            timeProvider.GetUtcNow());
    }

    private static bool TryCreateFinding(
        JsonElement item,
        AnalysisRequest request,
        out Finding finding,
        out string reason)
    {
        finding = default!;
        reason = "Alanlar eksik veya geçersiz.";

        if (item.ValueKind != JsonValueKind.Object)
            return false;

        var category = ReadString(item, "category");
        var severity = ReadString(item, "severity");
        var path = ReadString(item, "filePath");
        var title = ReadString(item, "title");
        var explanation = ReadString(item, "explanation");
        var recommendation = ReadString(item, "recommendation");
        var evidence = ReadString(item, "evidence");

        if (string.IsNullOrWhiteSpace(category) ||
            string.IsNullOrWhiteSpace(severity) ||
            string.IsNullOrWhiteSpace(path) ||
            string.IsNullOrWhiteSpace(title) ||
            string.IsNullOrWhiteSpace(explanation) ||
            string.IsNullOrWhiteSpace(recommendation) ||
            string.IsNullOrWhiteSpace(evidence) ||
            !ReadInt(item, "startLine", out var startLine) ||
            !ReadInt(item, "endLine", out var endLine) ||
            !ReadDouble(item, "confidence", out var confidence))
        {
            return false;
        }

        if (!request.AnalysisConfig.Categories.Contains(
                category, StringComparer.Ordinal) ||
            !Severities.Contains(severity) ||
            !double.IsFinite(confidence) ||
            confidence is < 0 or > 1)
        {
            reason = "Kategori, önem derecesi veya güven değeri geçersiz.";
            return false;
        }

        if (!item.TryGetProperty("cweId", out var cweElement) ||
            cweElement.ValueKind is not (
                JsonValueKind.String or JsonValueKind.Null))
        {
            reason = "cweId alanı geçersiz.";
            return false;
        }

        var cweId = cweElement.ValueKind == JsonValueKind.Null
            ? null
            : cweElement.GetString();

        if (cweId is not null && !CwePattern.IsMatch(cweId))
        {
            reason = "CWE biçimi geçersiz.";
            return false;
        }

        var file = request.Files.FirstOrDefault(
            x => string.Equals(x.Path, path, StringComparison.Ordinal));

        if (file is null ||
            startLine < 1 ||
            endLine < startLine ||
            (long)endLine - startLine > 200)
        {
            reason = "Dosya veya satır aralığı geçersiz.";
            return false;
        }

        var changedLines = file.ChangedLines.ToHashSet();

        for (long line = startLine; line <= endLine; line++)
        {
            if (!changedLines.Contains((int)line))
            {
                reason = "Bulgu değişen diff satırlarının dışında.";
                return false;
            }
        }

        finding = new Finding(
            Guid.NewGuid(),
            category,
            severity,
            cweId,
            path,
            startLine,
            endLine,
            title.Trim(),
            explanation.Trim(),
            recommendation.Trim(),
            confidence,
            evidence.Trim());

        return true;
    }

    private static string? ReadString(
        JsonElement element,
        string property)
    {
        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static bool ReadInt(
        JsonElement element,
        string property,
        out int result)
    {
        result = default;

        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetInt32(out result);
    }

    private static bool ReadDouble(
        JsonElement element,
        string property,
        out double result)
    {
        result = default;

        return element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number &&
               value.TryGetDouble(out result);
    }
}
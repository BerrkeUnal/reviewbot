using System.Text;
using ReviewBot.Application.GitHub;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

public static class PullRequestSummaryBuilder
{
    private static readonly string[] SeverityOrder =
        { "critical", "high", "medium", "low", "info" };

    // headSha marker'a konmaz: yeni commit geldiğinde aynı yorum
    // güncellenir, yeni yorum açılmaz.
    public static string Marker(int pullNumber) =>
        $"<!-- reviewbot:summary:pr-{pullNumber} -->";

    // analyzedFiles null olabilir: worker daha önce kaydedilmiş bir sonucu
    // yayınlamaya devam ediyorsa dosya listesi yeniden okunmaz.
    public static string Build(
        ReviewResult result,
        int pullNumber,
        string headSha,
        IReadOnlyList<ChangedFile>? analyzedFiles,
        GitHubCheckConclusion conclusion,
        string? detailsUrl)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentException.ThrowIfNullOrWhiteSpace(headSha);

        var builder = new StringBuilder();

        builder.AppendLine(Marker(pullNumber));
        builder.AppendLine("## ReviewBot güvenlik incelemesi");
        builder.AppendLine();
        builder.AppendLine($"- Sonuç: **{ConclusionText(conclusion)}**");
        builder.AppendLine($"- Bulgular: {SeverityLine(result.Findings)}");

        if (analyzedFiles is not null)
        {
            var languages = analyzedFiles
                .Select(file => file.Language)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(language => language, StringComparer.Ordinal)
                .ToList();

            var fileCount = analyzedFiles
                .Select(file => file.Path)
                .Distinct(StringComparer.Ordinal)
                .Count();

            builder.AppendLine(
                $"- Analiz edilen: {fileCount} dosya / {languages.Count} dil" +
                (languages.Count > 0 ? $" ({string.Join(", ", languages)})" : string.Empty));
        }

        builder.AppendLine($"- Commit: `{ShortSha(headSha)}`");

        if (result.Warnings.Count > 0)
        {
            builder.AppendLine(
                $"- Uyarılar: {string.Join(", ", result.Warnings.Take(10).Select(Escape))}" +
                (result.Warnings.Count > 10 ? " …" : string.Empty));
        }

        if (!string.IsNullOrWhiteSpace(detailsUrl))
            builder.AppendLine($"- Ayrıntılar: {detailsUrl}");

        builder.AppendLine();
        builder.AppendLine(Escape(Limit(result.Summary.Trim(), 2_000)));
        builder.AppendLine();
        builder.Append(
            "_Bu yorum otomatik üretilmiştir; birleştirme kararı insandadır._");

        return builder.ToString();
    }

    public static string SeverityLine(IReadOnlyList<Finding> findings)
    {
        if (findings.Count == 0)
            return "bulgu yok";

        var parts = SeverityOrder
            .Select(severity => (
                Severity: severity,
                Count: findings.Count(finding => string.Equals(
                    finding.Severity, severity,
                    StringComparison.OrdinalIgnoreCase))))
            .Where(item => item.Count > 0)
            .Select(item => $"{item.Count} {item.Severity}");

        return string.Join(", ", parts);
    }

    private static string ConclusionText(GitHubCheckConclusion conclusion) =>
        conclusion switch
        {
            GitHubCheckConclusion.Success => "temiz (success)",
            GitHubCheckConclusion.Neutral => "inceleme önerilir (neutral)",
            GitHubCheckConclusion.ActionRequired =>
                "insan incelemesi gerekli (action_required)",
            GitHubCheckConclusion.Failure => "analiz tamamlanamadı (failure)",
            _ => conclusion.ToString()
        };

    private static string ShortSha(string sha) =>
        sha.Length > 12 ? sha[..12] : sha;

    // Model çıktısının yorumda HTML/marker üretmesini engeller.
    private static string Escape(string value) =>
        value.Replace("<", "&lt;", StringComparison.Ordinal)
             .Replace(">", "&gt;", StringComparison.Ordinal);

    private static string Limit(string value, int length) =>
        value.Length <= length ? value : value[..length] + " …";
}

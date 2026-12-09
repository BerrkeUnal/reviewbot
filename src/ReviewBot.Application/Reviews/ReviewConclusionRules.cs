using ReviewBot.Application.GitHub;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

public static class ReviewConclusionRules
{
    // Rapordaki tablo:
    // bulgu yok -> success, info/low/medium -> neutral,
    // high/critical -> action_required.
    // Kısmi (partial) bir inceleme bulgu içermese bile temiz sayılmaz;
    // eksik analiz success olarak gösterilmez.
    public static GitHubCheckConclusion Determine(ReviewResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        if (result.Findings.Any(finding => IsHighRisk(finding.Severity)))
            return GitHubCheckConclusion.ActionRequired;

        if (result.Findings.Count > 0)
            return GitHubCheckConclusion.Neutral;

        return string.Equals(
            result.Status, "partial", StringComparison.OrdinalIgnoreCase)
            ? GitHubCheckConclusion.Neutral
            : GitHubCheckConclusion.Success;
    }

    public static bool IsHighRisk(string severity) =>
        string.Equals(severity, "critical", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(severity, "high", StringComparison.OrdinalIgnoreCase);
}

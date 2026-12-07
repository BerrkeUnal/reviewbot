using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ReviewBot.Application.GitHub;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Reviews;

public sealed record PreparedReviewFile(
    string Path,
    string Language,
    string? PatchSha256,
    IReadOnlyList<int> ChangedLines,
    int Additions,
    int Deletions,
    bool IsSkipped,
    string? SkipReason);

public sealed record PreparedReview(
    AnalysisRequest Request,
    IReadOnlyList<PreparedReviewFile> FileRecords,
    IReadOnlyList<string> Warnings);

public static class ReviewPreparation
{
    private static readonly HashSet<string> ExcludedDirectories =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ".git", "node_modules", "vendor", "bin", "obj",
            "dist", "build", "coverage", ".next"
        };

    private static readonly HashSet<string> SupportedLanguages =
    new(StringComparer.Ordinal)
    {
        "csharp",
        "java",
        "python",
        "javascript",
        "typescript"
    };

    public static PreparedReview Create(
        Guid reviewId,
        long installationId,
        RepositoryReference repository,
        PullRequestReference pullRequest,
        GitHubPullRequestSnapshot snapshot,
        AnalysisSettings settings)
    {
        if (reviewId == Guid.Empty)
            throw new ArgumentException("Review ID gerekli.", nameof(reviewId));

        if (installationId <= 0)
            throw new ArgumentOutOfRangeException(nameof(installationId));

        if (!string.Equals(
            pullRequest.HeadSha,
            snapshot.HeadSha,
            StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "Hazırlanan PR ile kuyruktaki HEAD SHA farklı.");
        }

        var analysisFiles = new List<ChangedFile>();
        var fileRecords = new List<PreparedReviewFile>();
        var warnings = new List<string>();

        foreach (var file in snapshot.Files)
        {
            if (string.IsNullOrWhiteSpace(file.Path) ||
                file.Path.Length > 1024 ||
                file.Additions < 0 ||
                file.Deletions < 0)
            {
                throw new ArgumentException(
                    "GitHub geçersiz dosya bilgisi döndürdü.",
                    nameof(snapshot));
            }

            var language = DetectLanguage(file.Path);
            var patchHash = file.Patch is null
                ? null
                : Convert.ToHexString(
                    SHA256.HashData(Encoding.UTF8.GetBytes(file.Patch)))
                    .ToLowerInvariant();

            IReadOnlyList<int> changedLines = Array.Empty<int>();
            string? skipReason;

            if (string.Equals(
                file.Status, "removed",
                StringComparison.OrdinalIgnoreCase))
            {
                skipReason = "FILE_REMOVED";
            }
            else if (IsExcluded(file.Path))
            {
                skipReason = "GENERATED_OR_VENDOR";
            }
            else if (string.IsNullOrWhiteSpace(file.Patch))
            {
                skipReason = "PATCH_UNAVAILABLE";
            }
            else if (!SupportedLanguages.Contains(language))
            {
                skipReason = "UNSUPPORTED_LANGUAGE";
            }
            else
            {
                try
                {
                    changedLines =
                        UnifiedDiffParser.GetAddedLineNumbers(file.Patch);

                    skipReason = changedLines.Count == 0
                        ? "NO_ADDED_LINES"
                        : null;
                }
                catch (Exception error) when (
                    error is FormatException or RegexMatchTimeoutException)
                {
                    skipReason = "INVALID_PATCH";
                }
            }

            fileRecords.Add(new PreparedReviewFile(
                file.Path,
                language,
                patchHash,
                changedLines,
                file.Additions,
                file.Deletions,
                skipReason is not null,
                skipReason));

            if (skipReason is null)
            {
                analysisFiles.Add(new ChangedFile(
                    file.Path,
                    language,
                    file.Patch,
                    changedLines,
                    Context: null));
            }
        }
        var skippedCount = fileRecords.Count(file => file.IsSkipped);

        if (skippedCount > 0)
            warnings.Add($"SKIPPED_FILES:{skippedCount}");

        if (snapshot.FilesTruncated)
            warnings.Add("GITHUB_FILES_TRUNCATED");

        if (analysisFiles.Count == 0)
            warnings.Add("NO_ANALYZABLE_FILES");

        var request = new AnalysisRequest(
            reviewId,
            installationId,
            repository,
            pullRequest,
            analysisFiles,
            settings);

        return new PreparedReview(request, fileRecords, warnings);
    }

    private static bool IsExcluded(string path)
    {
        var normalized = path.Replace('\\', '/');

        if (normalized.Split('/').Any(
            part => ExcludedDirectories.Contains(part)))
        {
            return true;
        }

        var name = Path.GetFileName(normalized);

        return name.EndsWith(".min.js", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".min.css", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".designer.cs", StringComparison.OrdinalIgnoreCase) ||
               name.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) ||
               name.Equals(
                   "package-lock.json",
                   StringComparison.OrdinalIgnoreCase) ||
               name.Equals(
                   "pnpm-lock.yaml",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string DetectLanguage(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".cs" => "csharp",
            ".fs" => "fsharp",
            ".py" => "python",
            ".js" or ".jsx" or ".mjs" => "javascript",
            ".ts" or ".tsx" => "typescript",
            ".java" => "java",
            ".go" => "go",
            ".rs" => "rust",
            ".php" => "php",
            ".rb" => "ruby",
            ".c" => "c",
            ".cpp" or ".cc" or ".h" or ".hpp" => "cpp",
            ".sql" => "sql",
            ".html" => "html",
            ".css" or ".scss" => "css",
            ".json" => "json",
            ".yaml" or ".yml" => "yaml",
            ".sh" => "shell",
            ".kt" => "kotlin",
            ".swift" => "swift",
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".pdf" =>
                "binary",
            _ => "text"
        };
}
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;

namespace ReviewBot.Tests.Support;

internal static class TestData
{
    public const string SqlPatch =
        "@@ -1,1 +1,2 @@\n context\n+var sql = \"SELECT * FROM Users WHERE Name = '\" + name + \"'\";";

    public static readonly IReadOnlyList<string> Categories = new[]
    {
        "sql_injection", "xss", "command_injection", "path_traversal",
        "hardcoded_secret", "insecure_deserialization", "authorization",
        "input_validation", "resource_management", "error_handling", "clean_code"
    };

    public static AnalysisSettings Settings(int maxFindings = 50, bool strict = false) =>
        new(Categories, 0.5, maxFindings, strict);

    public static AnalysisRequest Request(Guid? reviewId = null, params ChangedFile[] files) =>
        new(
            reviewId ?? Guid.NewGuid(),
            123,
            new RepositoryReference("octo", "repo", "main"),
            new PullRequestReference(7, new string('a', 40), new string('b', 40), "dev"),
            files,
            Settings());

    public static ChangedFile File(
        string path = "src/UserRepository.cs",
        string language = "csharp",
        string patch = SqlPatch) =>
        new(path, language, patch, UnifiedDiffParser.GetAddedLineNumbers(patch), null);

    public static Finding Finding(
        string severity = "high",
        string path = "src/UserRepository.cs",
        int line = 2,
        string category = "sql_injection") =>
        new(
            Guid.NewGuid(),
            category,
            severity,
            "CWE-89",
            path,
            line,
            line,
            "Başlık",
            "Açıklama",
            "Öneri",
            0.9,
            "kanıt");

    public static ReviewResult Result(
        Guid reviewId,
        string status = "completed",
        params Finding[] findings) =>
        new(
            reviewId,
            status,
            "Özet",
            findings,
            new ReviewUsage("test-model", 10, 5, 100, null),
            status == "partial" ? new[] { "SKIPPED_FILES:1" } : Array.Empty<string>(),
            "test-model",
            "p-1",
            "t-1",
            DateTimeOffset.UtcNow);

    // Modelin döndürdüğü ham JSON.
    public static string ModelJson(string path = "src/UserRepository.cs", int line = 2) =>
        $$"""
        {
          "summary": "SQL injection riski.",
          "findings": [{
            "category": "sql_injection", "severity": "high", "cweId": "CWE-89",
            "filePath": "{{path}}", "startLine": {{line}}, "endLine": {{line}},
            "title": "SQL birleştirme", "explanation": "Girdi sorguya ekleniyor.",
            "recommendation": "Parametreli sorgu kullanın.", "confidence": 0.9,
            "evidence": "\"SELECT ...\" + name"
          }]
        }
        """;
}

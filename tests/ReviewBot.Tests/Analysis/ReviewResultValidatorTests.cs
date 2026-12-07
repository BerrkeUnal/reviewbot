using System.Text.Json;
using ReviewBot.Application.Analysis;
using ReviewBot.Contracts;
using Xunit;

namespace ReviewBot.Tests.Analysis;

public sealed class ReviewResultValidatorTests
{
    private readonly ReviewResultValidator _validator =
        new(TimeProvider.System);

    [Fact]
    public void Validate_DropsFindingOutsideChangedLines()
    {
        var result = _validator.Validate(
            CreateRequest(strictMode: false),
            CreateRaw(42, 99),
            "prompt-v1",
            "taxonomy-v1");

        Assert.Equal("partial", result.Status);
        Assert.Single(result.Findings);
        Assert.Equal(42, result.Findings[0].StartLine);
        Assert.Contains(
            result.Warnings,
            warning => warning.Contains(
                "1 bulgu çıkarıldı", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_StrictModeRejectsInvalidFinding()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _validator.Validate(
                CreateRequest(strictMode: true),
                CreateRaw(99),
                "prompt-v1",
                "taxonomy-v1"));
    }

    [Fact]
    public void Validate_NoFindingsIsCompletedReview()
    {
        var result = _validator.Validate(
            CreateRequest(strictMode: false),
            CreateRaw(),
            "prompt-v1",
            "taxonomy-v1");

        Assert.Equal("completed", result.Status);
        Assert.Empty(result.Findings);
        Assert.Empty(result.Warnings);
    }

    private static AnalysisRequest CreateRequest(bool strictMode)
    {
        return new AnalysisRequest(
            Guid.NewGuid(),
            123,
            new RepositoryReference("octo", "repo", "main"),
            new PullRequestReference(
                7,
                new string('a', 40),
                new string('b', 40),
                "developer"),
            new[]
            {
                new ChangedFile(
                    "src/UserRepository.cs",
                    "csharp",
                    "@@ -41,0 +42,1 @@\n+ExecuteQuery(input);",
                    new[] { 42 },
                    null)
            },
            new AnalysisSettings(
                new[] { "sql_injection" },
                0.70,
                10,
                strictMode));
    }

    private static RawModelAnalysis CreateRaw(params int[] lines)
    {
        var findings = lines
            .Select(line => new
            {
                category = "sql_injection",
                severity = "high",
                cweId = "CWE-89",
                filePath = "src/UserRepository.cs",
                startLine = line,
                endLine = line,
                title = "Güvensiz sorgu",
                explanation = "Girdi sorguya doğrudan ekleniyor.",
                recommendation = "Parametreli sorgu kullanın.",
                confidence = 0.95,
                evidence = "ExecuteQuery(input)"
            })
            .ToArray();

        var content = JsonSerializer.Serialize(new
        {
            summary = "İnceleme tamamlandı.",
            findings
        });

        return new RawModelAnalysis(
            content,
            "test-model",
            12,
            5,
            100);
    }
}
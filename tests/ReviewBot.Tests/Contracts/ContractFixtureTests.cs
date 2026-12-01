using System.Text.Json;
using System.Text.Json.Serialization;
using ReviewBot.Contracts;
using Xunit;

namespace ReviewBot.Tests.Contracts;

public sealed class ContractFixtureTests
{
    private static readonly JsonSerializerOptions Options =
        new(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = false,
            NumberHandling = JsonNumberHandling.Strict,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            RespectNullableAnnotations = true
        };

    [Fact]
    public void AnalysisRequestFixture_MatchesCSharpContract()
    {
        var request = JsonSerializer.Deserialize<AnalysisRequest>(
            ReadFixture("examples/analysis-request.json"),
            Options);

        Assert.NotNull(request);
        Assert.Equal(17, request.PullRequest.Number);
        Assert.Equal("csharp", Assert.Single(request.Files).Language);
        Assert.Contains(42, request.Files[0].ChangedLines);

        using var serialized = JsonDocument.Parse(
            JsonSerializer.Serialize(request, Options));

        Assert.True(serialized.RootElement.TryGetProperty("reviewId", out _));
        Assert.False(serialized.RootElement.TryGetProperty("ReviewId", out _));
    }

    [Theory]
    [InlineData("review-result-with-finding.json", "completed", 1)]
    [InlineData("review-result-clean.json", "completed", 0)]
    [InlineData("review-result-partial.json", "partial", 0)]
    public void ReviewResultFixtures_MatchCSharpContract(
        string fileName,
        string expectedStatus,
        int expectedFindingCount)
    {
        var result = JsonSerializer.Deserialize<ReviewResult>(
            ReadFixture($"examples/{fileName}"),
            Options);

        Assert.NotNull(result);
        Assert.Equal(expectedStatus, result.Status);
        Assert.Equal(expectedFindingCount, result.Findings.Count);
        Assert.Equal(result.ModelId, result.Usage.Model);
        Assert.Equal(TimeSpan.Zero, result.RunAt.Offset);

        if (expectedStatus == "partial")
        {
            Assert.NotEmpty(result.Warnings);
        }
    }

    [Fact]
    public void Finding_PointsToAChangedLineInItsRequest()
    {
        var request = JsonSerializer.Deserialize<AnalysisRequest>(
            ReadFixture("examples/analysis-request.json"),
            Options);

        var result = JsonSerializer.Deserialize<ReviewResult>(
            ReadFixture("examples/review-result-with-finding.json"),
            Options);

        Assert.NotNull(request);
        Assert.NotNull(result);

        var file = Assert.Single(request.Files);
        var finding = Assert.Single(result.Findings);

        Assert.Equal(request.ReviewId, result.ReviewId);
        Assert.Equal(file.Path, finding.FilePath);
        Assert.True(finding.StartLine <= finding.EndLine);
        Assert.Contains(finding.StartLine, file.ChangedLines);
        Assert.Contains(finding.EndLine, file.ChangedLines);
    }

    [Fact]
    public void Schemas_UseTheSameTaxonomyValues()
    {
        using var taxonomy = JsonDocument.Parse(
            ReadFixture("taxonomy.v1.json"));

        using var requestSchema = JsonDocument.Parse(
            ReadFixture("schemas/analysis-request.schema.json"));

        using var resultSchema = JsonDocument.Parse(
            ReadFixture("schemas/review-result.schema.json"));

        var expectedLanguages = Values(
            taxonomy.RootElement.GetProperty("languages"));

        var expectedCategories = Values(
            taxonomy.RootElement.GetProperty("categories"));

        var expectedSeverities = Values(
            taxonomy.RootElement.GetProperty("severities"));

        var requestProperties =
            requestSchema.RootElement.GetProperty("properties");

        var resultProperties =
            resultSchema.RootElement.GetProperty("properties");

        var requestLanguages = Values(
            requestProperties.GetProperty("files")
                .GetProperty("items")
                .GetProperty("properties")
                .GetProperty("language")
                .GetProperty("enum"));

        var requestCategories = Values(
            requestProperties.GetProperty("analysisConfig")
                .GetProperty("properties")
                .GetProperty("categories")
                .GetProperty("items")
                .GetProperty("enum"));

        var findingProperties =
            resultProperties.GetProperty("findings")
                .GetProperty("items")
                .GetProperty("properties");

        var resultCategories = Values(
            findingProperties.GetProperty("category")
                .GetProperty("enum"));

        var resultSeverities = Values(
            findingProperties.GetProperty("severity")
                .GetProperty("enum"));

        Assert.Equal(expectedLanguages, requestLanguages);
        Assert.Equal(expectedCategories, requestCategories);
        Assert.Equal(expectedCategories, resultCategories);
        Assert.Equal(expectedSeverities, resultSeverities);
    }

    private static string ReadFixture(string relativePath)
    {
        return File.ReadAllText(Path.Combine(
            AppContext.BaseDirectory,
            "ContractFixtures",
            relativePath));
    }

    private static string[] Values(JsonElement array)
    {
        return array.EnumerateArray()
            .Select(item => item.GetString()!)
            .ToArray();
    }
}
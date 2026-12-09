using System.Text;
using ReviewBot.Application.Analysis;
using ReviewBot.Application.Reviews;
using ReviewBot.Tests.Support;

namespace ReviewBot.Tests.Analysis;

public sealed class AnalysisPreparationTests
{
    [Fact]
    public void Redactor_MasksKnownSecretsAndKeepsLineStructure()
    {
        var patch = string.Join('\n',
            "@@ -1,1 +1,7 @@",
            " var a = 1;",
            "+var key = \"AKIAABCDEFGHIJKLMNOP\";",
            "+var conn = \"Server=db;Password=SuperSecret1;\";",
            "+-----BEGIN RSA PRIVATE KEY-----",
            "+MIIEowIBAAKCAQEA",
            "+-----END RSA PRIVATE KEY-----",
            "+var token = \"ghp_" + new string('x', 36) + "\";");

        var (redacted, count) = SecretRedactor.RedactText(patch);

        Assert.Equal(patch.Split('\n').Length, redacted!.Split('\n').Length);
        Assert.Equal(
            UnifiedDiffParser.GetAddedLineNumbers(patch),
            UnifiedDiffParser.GetAddedLineNumbers(redacted));

        Assert.DoesNotContain("AKIAABCDEFGHIJKLMNOP", redacted);
        Assert.DoesNotContain("SuperSecret1", redacted);
        Assert.DoesNotContain("MIIEowIBAAKCAQEA", redacted);
        Assert.DoesNotContain("ghp_xxx", redacted);
        Assert.Contains("Password=[REDACTED:connection_string_password]", redacted);
        Assert.Contains("[REDACTED:aws_access_key]", redacted);
        Assert.Equal(6, count);
    }

    [Fact]
    public void Redactor_LeavesCleanCodeUntouched()
    {
        var (text, count) = SecretRedactor.RedactText(TestData.SqlPatch);

        Assert.Equal(TestData.SqlPatch, text);
        Assert.Equal(0, count);
    }

    [Fact]
    public void Chunker_KeepsSmallRequestAsSingleChunk()
    {
        var request = TestData.Request(null, TestData.File(), TestData.File("b.cs"));

        var chunks = AnalysisChunker.Split(request, 10_000);

        Assert.Single(chunks);
        Assert.Equal(2, chunks[0].Files.Count);
    }

    [Fact]
    public void Chunker_SplitsLargeFileOnHunkBoundariesWithRealLineMaps()
    {
        var patch = BuildPatch(hunks: 6, linesPerHunk: 40);
        var file = TestData.File("src/Big.cs", "csharp", patch);
        var request = TestData.Request(null, file);

        var chunks = AnalysisChunker.Split(request, 2_500);

        Assert.True(chunks.Count > 1);

        // Aynı dosyanın parçaları ayrı chunk'lardadır.
        Assert.All(chunks, chunk =>
            Assert.Equal(chunk.Files.Count, chunk.Files.Select(f => f.Path).Distinct().Count()));

        // Her parçanın satır haritası kendi patch'iyle tutarlı ve
        // birleşimi orijinal haritaya eşittir.
        var allLines = new List<int>();

        foreach (var piece in chunks.SelectMany(chunk => chunk.Files))
        {
            Assert.StartsWith("@@ ", piece.Patch);
            Assert.Equal(UnifiedDiffParser.GetAddedLineNumbers(piece.Patch), piece.ChangedLines);
            allLines.AddRange(piece.ChangedLines);
        }

        Assert.Equal(file.ChangedLines, allLines.OrderBy(x => x));
    }

    private static string BuildPatch(int hunks, int linesPerHunk)
    {
        var builder = new StringBuilder();

        for (var hunk = 0; hunk < hunks; hunk++)
        {
            var start = hunk * 100 + 1;
            builder.Append($"@@ -{start},1 +{start},{linesPerHunk + 1} @@\n");
            builder.Append(" context\n");

            for (var line = 0; line < linesPerHunk; line++)
                builder.Append($"+var value{hunk}_{line} = Compute({line});\n");
        }

        return builder.ToString().TrimEnd('\n');
    }
}

using ReviewBot.Application.Reviews;

namespace ReviewBot.Tests.Reviews;

public sealed class UnifiedDiffParserTests
{
    [Fact]
    public void GetAddedLineNumbers_HandlesMultipleHunks()
    {
        const string patch = """
            @@ -1,4 +1,5 @@
             context1
            -old
            +new1
            +new2
             context2
             context3
            @@ -10,2 +11 @@
            -old10
            +new11
            -old11
            \ No newline at end of file
            """;

        var lines = UnifiedDiffParser.GetAddedLineNumbers(patch);

        Assert.Equal(new[] { 2, 3, 11 }, lines.ToArray());
    }

    [Fact]
    public void GetAddedLineNumbers_HandlesNewAndDeletedFiles()
    {
        var newFile = UnifiedDiffParser.GetAddedLineNumbers(
            "@@ -0,0 +1 @@\n+first");

        var deletedFile = UnifiedDiffParser.GetAddedLineNumbers(
            "@@ -1 +0,0 @@\n-old");

        Assert.Equal(new[] { 1 }, newFile.ToArray());
        Assert.Empty(deletedFile);
        Assert.Empty(UnifiedDiffParser.GetAddedLineNumbers(null));
    }

    [Fact]
    public void GetAddedLineNumbers_RejectsTruncatedHunk()
    {
        const string patch =
            "@@ -1,2 +1,2 @@\n-old\n+new";

        Assert.Throws<FormatException>(() =>
            UnifiedDiffParser.GetAddedLineNumbers(patch));
    }
}
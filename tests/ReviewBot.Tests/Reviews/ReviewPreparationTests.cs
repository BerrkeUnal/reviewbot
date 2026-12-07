using ReviewBot.Application.GitHub;
using ReviewBot.Application.Reviews;
using ReviewBot.Contracts;

namespace ReviewBot.Tests.Reviews;

public sealed class ReviewPreparationTests
{
    [Fact]
    public void Create_PreparesMultipleLanguagesAndRecordsSkippedFiles()
    {
        var head = new string('a', 40);

        var snapshot = new GitHubPullRequestSnapshot(
            head,
            new[]
            {
                new GitHubChangedFile(
                    "src/App.cs", "modified", null,
                    "@@ -1 +1 @@\n-old\n+new", 1, 1),

                new GitHubChangedFile(
                    "web/app.js", "added", null,
                    "@@ -0,0 +1 @@\n+const value = 1;", 1, 0),

                new GitHubChangedFile(
                    "scripts/check.py", "added", null,
                    "@@ -0,0 +1 @@\n+print('ok')", 1, 0),

                new GitHubChangedFile(
                    "README", "modified", null,
                    "@@ -1 +1 @@\n-old\n+new", 1, 1),

                new GitHubChangedFile(
                    "assets/logo.png", "modified", null,
                    null, 1, 1),

                new GitHubChangedFile(
                    "node_modules/lib/index.js", "added", null,
                    "@@ -0,0 +1 @@\n+code", 1, 0),

                new GitHubChangedFile(
                    "src/Old.cs", "removed", null,
                    "@@ -1 +0,0 @@\n-old", 0, 1)
            },
            FilesTruncated: false);

        var prepared = ReviewPreparation.Create(
            Guid.NewGuid(),
            42,
            new RepositoryReference("acme", "project", "main"),
            new PullRequestReference(
                7, head, new string('b', 40), "author"),
            snapshot,
            new AnalysisSettings(
                new[] { "security" }, 0.7, 20, false));

        Assert.Equal(3, prepared.Request.Files.Count);
        Assert.Equal(7, prepared.FileRecords.Count);

        Assert.Contains(prepared.Request.Files,
            file => file.Language == "csharp");
        Assert.Contains(prepared.Request.Files,
            file => file.Language == "javascript");
        Assert.Contains(prepared.Request.Files,
            file => file.Language == "python");
        var unsupported = prepared.FileRecords.Single(
    file => file.Path == "README");

        Assert.True(unsupported.IsSkipped);
        Assert.Equal("UNSUPPORTED_LANGUAGE", unsupported.SkipReason);
        Assert.Contains("SKIPPED_FILES:4", prepared.Warnings);

        var binary = prepared.FileRecords.Single(
            file => file.Path == "assets/logo.png");

        Assert.True(binary.IsSkipped);
        Assert.Equal("PATCH_UNAVAILABLE", binary.SkipReason);

        var generated = prepared.FileRecords.Single(
            file => file.Path == "node_modules/lib/index.js");

        Assert.Equal("GENERATED_OR_VENDOR", generated.SkipReason);

        var csharp = prepared.FileRecords.Single(
            file => file.Path == "src/App.cs");

        Assert.Equal(new[] { 1 }, csharp.ChangedLines.ToArray());
        Assert.Equal(64, csharp.PatchSha256!.Length);
    }
}
using ReviewBot.Contracts;
using ReviewBot.Infrastructure.Analysis;
using Xunit;

namespace ReviewBot.Tests.Analysis;

public sealed class FileReviewPromptProviderTests
{
    [Fact]
    public async Task BuildAsync_LoadsLanguagesAndTracksChanges()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "reviewbot-prompts-" + Guid.NewGuid().ToString("N"));

        Directory.CreateDirectory(
            Path.Combine(directory, "languages"));

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(directory, "00-base-system.md"),
                "BASE");

            await File.WriteAllTextAsync(
                Path.Combine(directory, "10-taxonomy.md"),
                "TAXONOMY");

            await File.WriteAllTextAsync(
                Path.Combine(directory, "20-output-schema.md"),
                "OUTPUT");

            await File.WriteAllTextAsync(
                Path.Combine(directory, "languages/javascript.md"),
                "JAVASCRIPT_PROFILE");

            await File.WriteAllTextAsync(
                Path.Combine(directory, "languages/python.md"),
                "PYTHON_PROFILE");

            var request = new AnalysisRequest(
                Guid.NewGuid(),
                123,
                new RepositoryReference("octo", "repo", "main"),
                new PullRequestReference(
                    1,
                    new string('a', 40),
                    new string('b', 40),
                    "developer"),
                new[]
                {
                    new ChangedFile(
                        "src/a.ts", "typescript",
                        "+const a = 1;", new[] { 1 }, null),
                    new ChangedFile(
                        "src/b.py", "python",
                        "+a = 1", new[] { 1 }, null)
                },
                new AnalysisSettings(
                    new[] { "sql_injection" },
                    0.7, 10, false));

            var provider =
                new FileReviewPromptProvider(directory);

            var first = await provider.BuildAsync(
                request, CancellationToken.None);

            Assert.Contains("JAVASCRIPT_PROFILE", first.Text);
            Assert.Contains("PYTHON_PROFILE", first.Text);
            Assert.StartsWith("p-", first.PromptVersion);
            Assert.StartsWith("t-", first.TaxonomyVersion);

            var taxonomyPath = Path.Combine(
                directory, "10-taxonomy.md");

            await File.WriteAllTextAsync(
                taxonomyPath, "UPDATED_TAXONOMY");

            var changed = await provider.BuildAsync(
                request, CancellationToken.None);

            Assert.NotEqual(
                first.PromptVersion, changed.PromptVersion);

            Assert.NotEqual(
                first.TaxonomyVersion, changed.TaxonomyVersion);

            File.Delete(taxonomyPath);

            await Assert.ThrowsAsync<FileNotFoundException>(
                async () =>
                {
                    await provider.BuildAsync(
                        request, CancellationToken.None);
                });
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
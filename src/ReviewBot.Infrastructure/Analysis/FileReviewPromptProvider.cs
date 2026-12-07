using System.Security.Cryptography;
using System.Text;
using ReviewBot.Application.Analysis;
using ReviewBot.Contracts;

namespace ReviewBot.Infrastructure.Analysis;

public sealed class FileReviewPromptProvider(string promptDirectory)
    : IReviewPromptProvider
{
    public async Task<ReviewPrompt> BuildAsync(
        AnalysisRequest request,
        CancellationToken cancellationToken)
    {
        if (request.Files.Count == 0)
            throw new InvalidOperationException(
                "Prompt oluşturmak için analiz edilecek dosya yok.");

        var languageFiles = request.Files
            .Select(file => file.Language switch
            {
                "csharp" => "languages/csharp.md",
                "java" => "languages/java.md",
                "python" => "languages/python.md",
                "javascript" or "typescript" =>
                    "languages/javascript.md",
                _ => throw new InvalidOperationException(
                    $"Desteklenmeyen analiz dili: {file.Language}")
            })
            .Distinct(StringComparer.Ordinal)
            .OrderBy(path => path, StringComparer.Ordinal);

        var relativePaths = new[]
        {
            "00-base-system.md",
            "10-taxonomy.md",
            "20-output-schema.md"
        }.Concat(languageFiles);

        var sections = new List<(string Path, string Content)>();

        foreach (var relativePath in relativePaths)
        {
            var fullPath = Path.Combine(
                promptDirectory, relativePath);

            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    $"Prompt dosyası bulunamadı: {relativePath}",
                    fullPath);
            }

            var content = (
                await File.ReadAllTextAsync(
                    fullPath, cancellationToken)).Trim();

            if (string.IsNullOrWhiteSpace(content))
            {
                throw new InvalidOperationException(
                    $"Prompt dosyası boş: {relativePath}");
            }

            sections.Add((relativePath, content));
        }

        var text = string.Join(
            "\n\n",
            sections.Select(section =>
                $"## {section.Path}\n{section.Content}"));

        var taxonomy = sections.Single(
            section => section.Path == "10-taxonomy.md").Content;

        return new ReviewPrompt(
            text,
            "p-" + Hash(text),
            "t-" + Hash(taxonomy));
    }

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(
            Encoding.UTF8.GetBytes(value));

        return Convert.ToHexString(bytes)[..16]
            .ToLowerInvariant();
    }
}
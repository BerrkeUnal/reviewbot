using System.Text.Json;

namespace ReviewBot.Application.Analysis;

// Analiz kategorilerinin tek kaynağı contracts/taxonomy.v1.json'dur;
// worker kategorileri koda gömmek yerine bu dosyadan okur.
public static class TaxonomyCategories
{
    public static IReadOnlyList<string> Load(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "Taksonomi dosyası bulunamadı.", path);
        }

        return Parse(File.ReadAllText(path));
    }

    public static IReadOnlyList<string> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("categories", out var categories) ||
            categories.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException(
                "Taksonomi dosyasında categories dizisi yok.");
        }

        var result = categories
            .EnumerateArray()
            .Select(item => item.GetString())
            .Where(item => !string.IsNullOrWhiteSpace(item))
            .Select(item => item!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (result.Count == 0)
            throw new InvalidOperationException("Taksonomi kategorileri boş.");

        return result;
    }
}

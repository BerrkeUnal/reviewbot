using System.Globalization;
using System.Text.RegularExpressions;

namespace ReviewBot.Application.Reviews;

public static class UnifiedDiffParser
{
    private static readonly Regex HunkHeader = new(
        @"^@@ -\d+(?:,(?<oldCount>\d+))? \+(?<newStart>\d+)(?:,(?<newCount>\d+))? @@",
        RegexOptions.Compiled | RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    public static IReadOnlyList<int> GetAddedLineNumbers(string? patch)
    {
        if (string.IsNullOrEmpty(patch))
            return Array.Empty<int>();

        var addedLines = new SortedSet<int>();
        var inHunk = false;
        var newLine = 0;
        var oldRemaining = 0;
        var newRemaining = 0;

        using var reader = new StringReader(patch);
        string? line;

        while ((line = reader.ReadLine()) is not null)
        {
            if (line.StartsWith("@@ ", StringComparison.Ordinal))
            {
                if (inHunk)
                    throw new FormatException("Önceki diff bloğu tamamlanmadı.");

                var match = HunkHeader.Match(line);

                if (!match.Success)
                    throw new FormatException("Geçersiz diff blok başlığı.");

                oldRemaining = match.Groups["oldCount"].Success
                    ? int.Parse(
                        match.Groups["oldCount"].Value,
                        CultureInfo.InvariantCulture)
                    : 1;

                newRemaining = match.Groups["newCount"].Success
                    ? int.Parse(
                        match.Groups["newCount"].Value,
                        CultureInfo.InvariantCulture)
                    : 1;

                newLine = int.Parse(
                    match.Groups["newStart"].Value,
                    CultureInfo.InvariantCulture);

                inHunk = true;
                continue;
            }

            if (!inHunk)
                continue;

            if (line.StartsWith("\\ ", StringComparison.Ordinal))
                continue;

            if (line.Length == 0)
                throw new FormatException("Diff satırı boş olamaz.");

            switch (line[0])
            {
                case '+':
                    if (newRemaining <= 0 || newLine <= 0)
                        throw new FormatException("Geçersiz eklenen satır.");

                    addedLines.Add(newLine);
                    newLine++;
                    newRemaining--;
                    break;

                case '-':
                    if (oldRemaining <= 0)
                        throw new FormatException("Geçersiz silinen satır.");

                    oldRemaining--;
                    break;

                case ' ':
                    if (oldRemaining <= 0 || newRemaining <= 0)
                        throw new FormatException("Geçersiz bağlam satırı.");

                    oldRemaining--;
                    newRemaining--;
                    newLine++;
                    break;

                default:
                    throw new FormatException(
                        "Bilinmeyen diff satırı.");
            }

            if (oldRemaining == 0 && newRemaining == 0)
                inHunk = false;
        }

        if (inHunk)
            throw new FormatException("Diff bloğu eksik veya kesilmiş.");

        return addedLines.ToArray();
    }
}
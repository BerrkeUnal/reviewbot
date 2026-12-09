using System.Text.RegularExpressions;
using ReviewBot.Contracts;

namespace ReviewBot.Application.Analysis;

// LLM'e gönderilmeden önce bilinen secret desenlerini maskeler.
// Değer gizlenir, etiket kalır; model hâlâ "kodda sabit secret var"
// bulgusunu üretebilir ama gerçek değer dışarı çıkmaz.
public static class SecretRedactor
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    private static readonly (string Label, Regex Pattern)[] Patterns =
    {
        ("aws_access_key", new Regex(
            @"\b(AKIA|ASIA)[0-9A-Z]{16}\b",
            RegexOptions.CultureInvariant, RegexTimeout)),
        ("github_token", new Regex(
            @"\b(gh[pousr]_[A-Za-z0-9]{36,}|github_pat_[A-Za-z0-9_]{40,})\b",
            RegexOptions.CultureInvariant, RegexTimeout)),
        ("openai_key", new Regex(
            @"\bsk-(proj-)?[A-Za-z0-9_\-]{20,}\b",
            RegexOptions.CultureInvariant, RegexTimeout)),
        ("slack_token", new Regex(
            @"\bxox[abprs]-[A-Za-z0-9\-]{10,}\b",
            RegexOptions.CultureInvariant, RegexTimeout)),
        ("jwt", new Regex(
            @"\beyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\b",
            RegexOptions.CultureInvariant, RegexTimeout)),
        ("connection_string_password", new Regex(
            @"(?i)(\b(password|pwd)\s*=\s*)([^;""'\s]{4,})",
            RegexOptions.CultureInvariant, RegexTimeout)),
    };

    public static (AnalysisRequest Request, int RedactionCount) Redact(
        AnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var total = 0;
        var files = new List<ChangedFile>(request.Files.Count);

        foreach (var file in request.Files)
        {
            var (patch, patchCount) = RedactText(file.Patch);
            var (context, contextCount) = RedactText(file.Context);

            total += patchCount + contextCount;
            files.Add(file with { Patch = patch, Context = context });
        }

        return (request with { Files = files }, total);
    }

    // Satır satır çalışır: diff satır sayısı ve +/-/boşluk önekleri
    // korunur, böylece modelin gördüğü satır numaraları kaymaz.
    public static (string? Text, int Count) RedactText(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return (text, 0);

        var count = 0;
        var inPrivateKey = false;
        var lines = text.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            var prefix = line.Length > 0 && line[0] is '+' or '-' or ' '
                ? line[..1]
                : string.Empty;

            if (line.Contains("PRIVATE KEY-----", StringComparison.Ordinal) &&
                line.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                inPrivateKey = true;
            }

            if (inPrivateKey)
            {
                if (line.Contains("-----END", StringComparison.Ordinal))
                    inPrivateKey = false;

                lines[i] = prefix + "[REDACTED:private_key]";
                count++;
                continue;
            }

            foreach (var (label, pattern) in Patterns)
            {
                try
                {
                    line = pattern.Replace(line, match =>
                    {
                        count++;

                        // Bağlantı dizesinde anahtar adını koruyup
                        // yalnızca değeri maskeliyoruz.
                        return label == "connection_string_password"
                            ? match.Groups[1].Value + $"[REDACTED:{label}]"
                            : $"[REDACTED:{label}]";
                    });
                }
                catch (RegexMatchTimeoutException)
                {
                    // Taranamayan satırı göndermek yerine maskeliyoruz.
                    line = prefix + "[REDACTED:unscannable]";
                    count++;
                    break;
                }
            }

            lines[i] = line;
        }

        return (string.Join('\n', lines), count);
    }
}

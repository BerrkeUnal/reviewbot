using Microsoft.Extensions.Configuration;

namespace ReviewBot.Infrastructure.Configuration;

// Worker açılışında zorunlu ayarları kontrol eder; eksik varsa ilk işte
// değil, başlarken anlaşılır hata verilir. Yalnızca anahtar adları
// döner, değerler asla.
public static class WorkerConfigurationValidator
{
    public static IReadOnlyList<string> FindMissing(
        IConfiguration configuration,
        string analysisProvider)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var missing = new List<string>();

        void Require(string key, string alias)
        {
            if (string.IsNullOrWhiteSpace(configuration[key]))
                missing.Add($"{key} ({alias})");
        }

        Require("ConnectionStrings:ReviewBot", "MYSQL_CONNECTION_STRING");
        Require("GitHub:ClientId", "GITHUB_APP_ID");

        if (string.IsNullOrWhiteSpace(configuration["GitHub:PrivateKey"]) &&
            string.IsNullOrWhiteSpace(configuration["GitHub:PrivateKeyPath"]))
        {
            missing.Add("GitHub:PrivateKey veya GitHub:PrivateKeyPath (GITHUB_APP_PRIVATE_KEY)");
        }

        switch (analysisProvider)
        {
            case "openai":
                Require("OpenAI:ApiKey", "OPENAI_API_KEY");
                Require("OpenAI:Model", "OpenAI:Model");
                break;

            case "ollama":
                Require("Ollama:Model", "Ollama:Model");
                break;
        }

        return missing;
    }
}

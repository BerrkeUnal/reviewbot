using Microsoft.Extensions.Configuration;

namespace ReviewBot.Infrastructure.Configuration;

// Çalışma raporundaki ortam değişkeni adlarını uygulamanın config
// anahtarlarına eşler. Anahtar zaten tanımlıysa (appsettings,
// user-secrets, ConnectionStrings__ReviewBot gibi) ona dokunulmaz.
public static class EnvironmentVariableAliases
{
    private static readonly (string Variable, string Key)[] Map =
    {
        ("MYSQL_CONNECTION_STRING", "ConnectionStrings:ReviewBot"),
        ("GITHUB_WEBHOOK_SECRET", "GitHub:WebhookSecret"),
        // GitHub, JWT "iss" alanında App ID veya Client ID kabul eder.
        ("GITHUB_APP_ID", "GitHub:ClientId"),
        ("GITHUB_APP_PRIVATE_KEY", "GitHub:PrivateKey"),
        ("OPENAI_API_KEY", "OpenAI:ApiKey")
    };

    public static IReadOnlyDictionary<string, string?> Resolve(
        IConfiguration configuration,
        Func<string, string?> getVariable)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(getVariable);

        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        foreach (var (variable, key) in Map)
        {
            var value = getVariable(variable);

            if (string.IsNullOrWhiteSpace(value) ||
                !string.IsNullOrWhiteSpace(configuration[key]))
            {
                continue;
            }

            // Secret store'lar PEM satır sonlarını çoğu zaman "\n" olarak saklar.
            values[key] = variable == "GITHUB_APP_PRIVATE_KEY"
                ? value.Replace("\\n", "\n", StringComparison.Ordinal)
                : value;
        }

        // APP_PUBLIC_URL dashboard'un temel adresidir; Check Run "details"
        // bağlantısı {APP_PUBLIC_URL}/reviews/{reviewId} olur.
        var publicUrl = getVariable("APP_PUBLIC_URL");

        if (!string.IsNullOrWhiteSpace(publicUrl) &&
            string.IsNullOrWhiteSpace(configuration["Worker:ReviewDetailsUrlTemplate"]))
        {
            values["Worker:ReviewDetailsUrlTemplate"] =
                publicUrl.TrimEnd('/') + "/reviews/{reviewId}";
        }

        return values;
    }

    public static void AddReviewBotEnvironmentAliases(this IConfigurationManager configuration) =>
        configuration.AddInMemoryCollection(
            Resolve(configuration, Environment.GetEnvironmentVariable));
}

namespace ReviewBot.Api.Controllers;

// "GitHub" bölümünden bağlanır. WebhookSecret uygulama açılışında
// zorunludur (Program.cs ValidateOnStart).
public sealed class GitHubWebhookOptions
{
    // GitHub webhook payload'larını 25 MB ile sınırlar.
    public const long DefaultMaxPayloadBytes = 25L * 1024 * 1024;

    public string WebhookSecret { get; set; } = string.Empty;

    // "owner/name" veya "owner/*"; boşsa tüm repository'ler kabul edilir.
    public string[] AllowedRepositories { get; set; } = Array.Empty<string>();

    public long MaxWebhookPayloadBytes { get; set; } = DefaultMaxPayloadBytes;
}

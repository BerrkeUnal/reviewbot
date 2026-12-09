using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace ReviewBot.Tests.Support;

// API açılışta GitHub:WebhookSecret ister. Testler makinedeki
// user-secrets'a bağlı kalmasın diye sabit bir test secret'ı verilir.
public sealed class ReviewBotApiFactory : WebApplicationFactory<Program>
{
    public const string WebhookSecret = "test-webhook-secret";

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureAppConfiguration((_, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GitHub:WebhookSecret"] = WebhookSecret
            }));
}

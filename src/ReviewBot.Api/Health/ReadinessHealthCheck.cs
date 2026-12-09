using Microsoft.Extensions.Diagnostics.HealthChecks;
using ReviewBot.Infrastructure.Persistence;

namespace ReviewBot.Api.Health;

// /health/ready: zorunlu yapılandırma var mı ve MySQL'e bağlanılıyor mu?
// Secret değerleri okunmaz/loglanmaz; yalnızca tanımlı olup olmadıklarına bakılır.
public sealed class ReadinessHealthCheck(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString("ReviewBot")))
            missing.Add("ConnectionStrings:ReviewBot");

        if (string.IsNullOrWhiteSpace(configuration["GitHub:WebhookSecret"]))
            missing.Add("GitHub:WebhookSecret");

        if (missing.Count > 0)
        {
            return HealthCheckResult.Unhealthy(
                "Eksik yapılandırma: " + string.Join(", ", missing));
        }

        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ReviewBotDbContext>();

            return await db.Database.CanConnectAsync(cancellationToken)
                ? HealthCheckResult.Healthy()
                : HealthCheckResult.Unhealthy("MySQL bağlantısı kurulamadı.");
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Bağlantı dizesi hata mesajına sızmasın diye yalnızca tür adı.
            return HealthCheckResult.Unhealthy(
                $"MySQL kontrolü başarısız ({error.GetType().Name}).");
        }
    }
}

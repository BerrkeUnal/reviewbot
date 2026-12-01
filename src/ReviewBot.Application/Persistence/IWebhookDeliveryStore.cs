using ReviewBot.Domain.GitHub;

namespace ReviewBot.Application.Persistence;

public enum WebhookRegistrationResult
{
    Added,
    Duplicate,
    PayloadMismatch
}

public interface IWebhookDeliveryStore
{
    Task<WebhookRegistrationResult> TryRegisterAsync(
        WebhookDelivery delivery,
        CancellationToken cancellationToken);
}
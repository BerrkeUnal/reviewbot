using Microsoft.EntityFrameworkCore;
using MySql.Data.MySqlClient;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;

namespace ReviewBot.Infrastructure.Persistence;

public sealed class EfWebhookDeliveryStore(
    ReviewBotDbContext dbContext) : IWebhookDeliveryStore
{
    public async Task<WebhookRegistrationResult> TryRegisterAsync(
        WebhookDelivery delivery,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(delivery);

        if (string.IsNullOrWhiteSpace(delivery.DeliveryId))
        {
            throw new ArgumentException(
                "DeliveryId boş olamaz.", nameof(delivery));
        }

        if (string.IsNullOrWhiteSpace(delivery.PayloadSha256))
        {
            throw new ArgumentException(
                "PayloadSha256 boş olamaz.", nameof(delivery));
        }

        dbContext.WebhookDeliveries.Add(delivery);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return WebhookRegistrationResult.Added;
        }
        catch (DbUpdateException exception)
            when (exception.InnerException is MySqlException { Number: 1062 })
        {
            dbContext.Entry(delivery).State = EntityState.Detached;

            var existingHash = await dbContext.WebhookDeliveries
                .AsNoTracking()
                .Where(x => x.DeliveryId == delivery.DeliveryId)
                .Select(x => x.PayloadSha256)
                .SingleOrDefaultAsync(cancellationToken);

            if (existingHash is null)
            {
                throw;
            }

            return string.Equals(
                existingHash,
                delivery.PayloadSha256,
                StringComparison.OrdinalIgnoreCase)
                ? WebhookRegistrationResult.Duplicate
                : WebhookRegistrationResult.PayloadMismatch;
        }
    }
}
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;

namespace ReviewBot.Api.Controllers;

[ApiController]
[Route("api/webhooks/github")]
public sealed class GitHubWebhookController(
    IOptions<GitHubWebhookOptions> options,
    IWebhookDeliveryStore deliveryStore,
    IPullRequestIngestionStore pullRequestIngestionStore,
    ILogger<GitHubWebhookController> logger) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var secret = settings.WebhookSecret;

        if (string.IsNullOrWhiteSpace(secret))
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "webhook_secret_not_configured" });
        }

        var deliveryId = Request.Headers["X-GitHub-Delivery"].ToString();
        var eventName = Request.Headers["X-GitHub-Event"].ToString();

        if (string.IsNullOrWhiteSpace(deliveryId) ||
            deliveryId.Length > 100 ||
            string.IsNullOrWhiteSpace(eventName) ||
            eventName.Length > 100)
        {
            return BadRequest(new { error = "invalid_github_headers" });
        }

        // Payload'ın kendisi loglanmaz; yalnızca kimlik alanları.
        using var scope = logger.BeginScope(new Dictionary<string, object>
        {
            ["deliveryId"] = deliveryId,
            ["event"] = eventName
        });

        var payload = await ReadBodyAsync(
            settings.MaxWebhookPayloadBytes, cancellationToken);

        if (payload is null)
        {
            logger.LogWarning(
                "Webhook reddedildi: gövde {Limit} bayt sınırını aşıyor.",
                settings.MaxWebhookPayloadBytes);

            return StatusCode(
                StatusCodes.Status413PayloadTooLarge,
                new { error = "payload_too_large" });
        }

        var signature = Request.Headers["X-Hub-Signature-256"].ToString();

        if (!GitHubWebhookSignature.IsValid(
                payload, signature, secret))
        {
            logger.LogWarning("Webhook reddedildi: imza geçersiz.");
            return Unauthorized(new { error = "invalid_signature" });
        }

        string? action;

        try
        {
            using var document = JsonDocument.Parse(payload);

            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return BadRequest(new { error = "invalid_payload" });
            }

            action = document.RootElement.TryGetProperty(
                    "action", out var actionElement) &&
                actionElement.ValueKind == JsonValueKind.String
                    ? actionElement.GetString()
                    : null;
        }
        catch (JsonException)
        {
            return BadRequest(new { error = "invalid_payload" });
        }

        if (action?.Length > 100)
        {
            return BadRequest(new { error = "invalid_action" });
        }

        var delivery = new WebhookDelivery
        {
            DeliveryId = deliveryId,
            EventName = eventName,
            Action = action,
            PayloadSha256 = Convert.ToHexString(
                SHA256.HashData(payload)).ToLowerInvariant(),
            ReceivedAtUtc = DateTime.UtcNow
        };

        var shouldQueue = eventName == "pull_request" &&
            action is ("opened" or "reopened" or
                       "synchronize" or "ready_for_review");

        if (shouldQueue)
        {
            if (!GitHubPullRequestPayload.TryParse(
                    payload, out var pullRequestEvent) ||
                pullRequestEvent is null)
            {
                return BadRequest(
                    new { error = "invalid_pull_request_payload" });
            }

            var allowed = RepositoryAllowList.IsAllowed(
                settings.AllowedRepositories,
                pullRequestEvent.Owner,
                pullRequestEvent.RepositoryName);

            if (!allowed)
            {
                logger.LogInformation(
                    "Webhook yok sayıldı: {Owner}/{Repository} izin listesinde değil.",
                    pullRequestEvent.Owner,
                    pullRequestEvent.RepositoryName);
            }
            else if (!pullRequestEvent.IsDraft &&
                     pullRequestEvent.State == "open")
            {
                var ingestionResult =
                    await pullRequestIngestionStore.IngestAsync(
                        delivery,
                        pullRequestEvent,
                        cancellationToken);

                logger.LogInformation(
                    "Webhook işlendi: {Action} {Owner}/{Repository}#{PullNumber} -> {Result}.",
                    action,
                    pullRequestEvent.Owner,
                    pullRequestEvent.RepositoryName,
                    pullRequestEvent.Number,
                    ingestionResult);

                return ingestionResult switch
                {
                    PullRequestIngestionResult.Queued =>
                        Accepted(new { status = "queued", deliveryId }),

                    PullRequestIngestionResult.AlreadyScheduled =>
                        Accepted(new { status = "already_scheduled", deliveryId }),

                    PullRequestIngestionResult.StaleEvent =>
                        Accepted(new { status = "stale_event", deliveryId }),

                    PullRequestIngestionResult.DuplicateDelivery =>
                        Accepted(new { status = "duplicate", deliveryId }),

                    PullRequestIngestionResult.PayloadMismatch =>
                        Conflict(
                            new { error = "delivery_payload_mismatch" }),

                    _ => StatusCode(
                        StatusCodes.Status500InternalServerError)
                };
            }
        }

        delivery.ProcessedAtUtc = DateTime.UtcNow;

        var registration = await deliveryStore.TryRegisterAsync(
            delivery, cancellationToken);

        logger.LogInformation(
            "Webhook kaydedildi (kuyruğa alınmadı): {Action} -> {Result}.",
            action,
            registration);

        return registration switch
        {
            // Rapor: kuyruğa alınmayan olaylar ve duplicate delivery de
            // 202 döner; GitHub yeniden göndermez, yeni job oluşmaz.
            WebhookRegistrationResult.Added =>
                Accepted(new
                {
                    status = eventName == "pull_request"
                        ? "ignored"
                        : "recorded",
                    deliveryId
                }),

            WebhookRegistrationResult.Duplicate =>
                Accepted(new { status = "duplicate", deliveryId }),

            WebhookRegistrationResult.PayloadMismatch =>
                Conflict(new { error = "delivery_payload_mismatch" }),

            _ => StatusCode(
                StatusCodes.Status500InternalServerError)
        };
    }

    // Gövdeyi sınırla birlikte okur; sınır aşılırsa null döner.
    // Kestrel'in kendi sınırı da aynı değere çekilir.
    private async Task<byte[]?> ReadBodyAsync(
        long maxBytes,
        CancellationToken cancellationToken)
    {
        var sizeFeature = HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>();

        if (sizeFeature is { IsReadOnly: false })
            sizeFeature.MaxRequestBodySize = maxBytes;

        if (Request.ContentLength > maxBytes)
            return null;

        using var bodyStream = new MemoryStream();
        var buffer = new byte[81920];
        int read;

        while ((read = await Request.Body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            if (bodyStream.Length + read > maxBytes)
                return null;

            bodyStream.Write(buffer, 0, read);
        }

        return bodyStream.ToArray();
    }
}

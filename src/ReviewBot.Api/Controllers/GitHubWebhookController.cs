using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using ReviewBot.Application.GitHub;
using ReviewBot.Application.Persistence;
using ReviewBot.Domain.GitHub;

namespace ReviewBot.Api.Controllers;

[ApiController]
[Route("api/webhooks/github")]
public sealed class GitHubWebhookController(
    IConfiguration configuration,
    IWebhookDeliveryStore deliveryStore,
    IPullRequestIngestionStore pullRequestIngestionStore) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Receive(
        CancellationToken cancellationToken)
    {
        var secret = configuration["GitHub:WebhookSecret"];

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

        using var bodyStream = new MemoryStream();
        await Request.Body.CopyToAsync(bodyStream, cancellationToken);
        var payload = bodyStream.ToArray();

        var signature = Request.Headers["X-Hub-Signature-256"].ToString();

        if (!GitHubWebhookSignature.IsValid(
                payload, signature, secret))
        {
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

            if (!pullRequestEvent.IsDraft &&
                pullRequestEvent.State == "open")
            {
                var ingestionResult =
                    await pullRequestIngestionStore.IngestAsync(
                        delivery,
                        pullRequestEvent,
                        cancellationToken);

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
}
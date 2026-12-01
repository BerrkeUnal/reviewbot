namespace ReviewBot.Domain.GitHub;

public sealed class WebhookDelivery
{
    public string DeliveryId { get; set; } = string.Empty;
    public string EventName { get; set; } = string.Empty;
    public string? Action { get; set; }
    public string PayloadSha256 { get; set; } = string.Empty;
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public string? ErrorCode { get; set; }
}
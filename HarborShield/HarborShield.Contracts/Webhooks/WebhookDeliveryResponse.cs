namespace HarborShield.Contracts.Webhooks;

public record WebhookDeliveryResponse(
    Guid Id,
    Guid WebhookEndpointId,
    string EventType,
    string Status,
    int Attempts,
    DateTimeOffset CreatedAt,
    DateTimeOffset NextAttemptAt,
    DateTimeOffset? DeliveredAt,
    DateTimeOffset? DeadLetteredAt,
    string? LastError);

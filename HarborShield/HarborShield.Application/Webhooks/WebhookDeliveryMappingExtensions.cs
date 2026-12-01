using HarborShield.Contracts.Webhooks;
using HarborShield.Domain.Webhooks;

namespace HarborShield.Application.Webhooks;

public static class WebhookDeliveryMappingExtensions
{
    public static WebhookDeliveryResponse ToResponse(this WebhookDelivery d) => new(
        d.Id, d.WebhookEndpointId, d.EventType, d.Status.ToString(), d.Attempts,
        d.CreatedAt, d.NextAttemptAt, d.DeliveredAt, d.DeadLetteredAt, d.LastError);
}

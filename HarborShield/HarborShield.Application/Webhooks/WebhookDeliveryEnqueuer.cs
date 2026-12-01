using System.Text.Json;
using HarborShield.Application.Common.Interfaces;
using HarborShield.Domain.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Application.Webhooks;

public class WebhookDeliveryEnqueuer(IApplicationDbContext db, TimeProvider clock)
{
    public async Task EnqueueAsync(string eventType, object payload, CancellationToken cancellationToken)
    {
        var activeEndpoints = await db.WebhookEndpoints
            .Where(w => w.IsActive)
            .ToListAsync(cancellationToken);

        var subscribed = activeEndpoints.Where(e => e.IsSubscribedTo(eventType)).ToList();
        if (subscribed.Count == 0)
            return;

        var payloadJson = JsonSerializer.Serialize(payload);

        foreach (var endpoint in subscribed)
        {
            db.WebhookDeliveries.Add(WebhookDelivery.Create(endpoint.Id, eventType, payloadJson, clock.GetUtcNow()));
        }
    }
}

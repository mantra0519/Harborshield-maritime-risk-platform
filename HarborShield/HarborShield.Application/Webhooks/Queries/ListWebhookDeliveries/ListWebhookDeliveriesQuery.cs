using HarborShield.Application.Common.Interfaces;
using HarborShield.Contracts.Webhooks;
using HarborShield.Domain.Webhooks;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Application.Webhooks.Queries.ListWebhookDeliveries;

public record ListWebhookDeliveriesQuery(WebhookDeliveryStatus? Status, int Limit = 50) : IRequest<IReadOnlyList<WebhookDeliveryResponse>>;

public class ListWebhookDeliveriesQueryHandler(IApplicationDbContext db)
    : IRequestHandler<ListWebhookDeliveriesQuery, IReadOnlyList<WebhookDeliveryResponse>>
{
    public async ValueTask<IReadOnlyList<WebhookDeliveryResponse>> Handle(ListWebhookDeliveriesQuery request, CancellationToken cancellationToken)
    {
        var query = db.WebhookDeliveries.AsNoTracking();
        if (request.Status is { } status)
            query = query.Where(d => d.Status == status);

        var deliveries = await query
            .OrderByDescending(d => d.CreatedAt)
            .Take(Math.Clamp(request.Limit, 1, 200))
            .ToListAsync(cancellationToken);

        return deliveries.Select(d => d.ToResponse()).ToList();
    }
}

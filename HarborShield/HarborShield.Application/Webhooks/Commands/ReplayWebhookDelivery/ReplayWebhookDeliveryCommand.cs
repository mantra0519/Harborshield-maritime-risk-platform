using HarborShield.Application.Common.Exceptions;
using HarborShield.Application.Common.Interfaces;
using HarborShield.Contracts.Webhooks;
using HarborShield.Domain.Webhooks;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Application.Webhooks.Commands.ReplayWebhookDelivery;

public record ReplayWebhookDeliveryCommand(Guid DeliveryId) : IRequest<WebhookDeliveryResponse>;

public class ReplayWebhookDeliveryCommandHandler(IApplicationDbContext db, TimeProvider clock)
    : IRequestHandler<ReplayWebhookDeliveryCommand, WebhookDeliveryResponse>
{
    public async ValueTask<WebhookDeliveryResponse> Handle(ReplayWebhookDeliveryCommand request, CancellationToken cancellationToken)
    {
        var delivery = await db.WebhookDeliveries.FirstOrDefaultAsync(d => d.Id == request.DeliveryId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookDelivery), request.DeliveryId);

        if (delivery.Status != WebhookDeliveryStatus.DeadLettered)
            throw new ConflictException($"Delivery is {delivery.Status}; only dead-lettered deliveries can be replayed.");

        delivery.Replay(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return delivery.ToResponse();
    }
}

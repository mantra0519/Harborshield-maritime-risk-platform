using HarborShield.Application.Webhooks.Commands.ReplayWebhookDelivery;
using HarborShield.Application.Webhooks.Queries.ListWebhookDeliveries;
using HarborShield.Contracts.Webhooks;
using HarborShield.Domain.Webhooks;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HarborShield.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("api")]
[Route("api/webhook-deliveries")]
public class WebhookDeliveriesController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<IReadOnlyList<WebhookDeliveryResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebhookDeliveryResponse>>> List(
        [FromQuery] WebhookDeliveryStatus? status,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new ListWebhookDeliveriesQuery(status, limit), cancellationToken));

    [HttpPost("{deliveryId:guid}/replay")]
    [ProducesResponseType<WebhookDeliveryResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<WebhookDeliveryResponse>> Replay(Guid deliveryId, CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ReplayWebhookDeliveryCommand(deliveryId), cancellationToken));
}

using HarborShield.Application.Common.Interfaces;
using HarborShield.Application.Common.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Api.Controllers.FakeVendor;

[ApiController]
[Route("api/fake-customer/webhook-receiver")]
public class FakeCustomerWebhookController(IApplicationDbContext db, TimeProvider clock) : ControllerBase
{
    [HttpPost("{endpointId:guid}")]
    public async Task<IActionResult> Receive(Guid endpointId, CancellationToken cancellationToken)
    {
        var endpoint = await db.WebhookEndpoints
            .AsNoTracking()
            .FirstOrDefaultAsync(w => w.Id == endpointId, cancellationToken);

        if (endpoint is null)
            return NotFound();

        Request.EnableBuffering();
        using var reader = new StreamReader(Request.Body, leaveOpen: true);
        var rawBody = await reader.ReadToEndAsync(cancellationToken);
        Request.Body.Position = 0;

        if (!Request.Headers.TryGetValue("X-HarborShield-Signature", out var signature)
            || !Request.Headers.TryGetValue("X-HarborShield-Timestamp", out var timestamp))
            return Unauthorized("Missing signature headers.");

        if (!HmacSigner.VerifyTimestamped(endpoint.Secret, rawBody, timestamp.ToString(), signature.ToString(), clock.GetUtcNow(), TimeSpan.FromMinutes(5)))
            return Unauthorized("Signature verification failed.");

        if (Random.Shared.NextDouble() < 0.15)
            return StatusCode(StatusCodes.Status503ServiceUnavailable);

        return Ok();
    }
}

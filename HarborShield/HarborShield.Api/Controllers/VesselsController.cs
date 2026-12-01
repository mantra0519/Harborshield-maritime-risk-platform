using HarborShield.Application.Vessels.Commands.RegisterVessel;
using HarborShield.Application.Vessels.Commands.SubmitVesselPosition;
using HarborShield.Application.Vessels.Queries.GetVesselById;
using HarborShield.Application.Vessels.Queries.GetVesselTrack;
using HarborShield.Application.Vessels.Queries.ListVessels;
using HarborShield.Contracts.Vessels;
using HarborShield.Api.Idempotency;
using Mediator;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace HarborShield.Api.Controllers;

[ApiController]
[Authorize]
[EnableRateLimiting("api")]
[Route("api/vessels")]
public class VesselsController(IMediator mediator) : ControllerBase
{
    [HttpPost]
    [Idempotent]
    [ProducesResponseType<VesselResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<VesselResponse>> Register(
        [FromBody] RegisterVesselRequest request,
        CancellationToken cancellationToken)
    {
        var command = new RegisterVesselCommand(request.ImoNumber, request.Name, request.FlagCountry, request.DeclaredType, request.Mmsi);
        var result = await mediator.Send(command, cancellationToken);

        return CreatedAtAction(nameof(GetById), new { vesselId = result.Id }, result);
    }

    [HttpGet]
    [ProducesResponseType<IReadOnlyList<VesselResponse>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<VesselResponse>>> List(CancellationToken cancellationToken) =>
        Ok(await mediator.Send(new ListVesselsQuery(), cancellationToken));

    [HttpGet("{vesselId:guid}/track")]
    [ProducesResponseType<VesselTrackResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<VesselTrackResponse>> Track(Guid vesselId, [FromQuery] int maxPoints = 200, CancellationToken cancellationToken = default) =>
        Ok(await mediator.Send(new GetVesselTrackQuery(vesselId, maxPoints), cancellationToken));

    [HttpGet("{vesselId:guid}")]
    [ProducesResponseType<VesselResponse>(StatusCodes.Status200OK)]
    public async Task<ActionResult<VesselResponse>> GetById(Guid vesselId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetVesselByIdQuery(vesselId), cancellationToken);
        return Ok(result);
    }

    [HttpPost("{vesselId:guid}/positions")]
    [Idempotent]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    public async Task<IActionResult> SubmitPosition(
        Guid vesselId,
        [FromBody] SubmitVesselPositionRequest request,
        CancellationToken cancellationToken)
    {
        var command = new SubmitVesselPositionCommand(
            vesselId,
            request.Latitude,
            request.Longitude,
            request.SpeedKnots,
            request.HeadingDegrees,
            request.Destination,
            request.RecordedAt);

        var positionEventId = await mediator.Send(command, cancellationToken);

        return Accepted(new { positionEventId });
    }
}

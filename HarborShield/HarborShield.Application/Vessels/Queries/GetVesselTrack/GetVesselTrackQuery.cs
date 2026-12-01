using HarborShield.Application.Common.Exceptions;
using HarborShield.Application.Common.Interfaces;
using HarborShield.Contracts.Vessels;
using HarborShield.Domain.Vessels;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Application.Vessels.Queries.GetVesselTrack;

public record GetVesselTrackQuery(Guid VesselId, int MaxPoints = 200) : IRequest<VesselTrackResponse>;

public class GetVesselTrackQueryHandler(IApplicationDbContext db) : IRequestHandler<GetVesselTrackQuery, VesselTrackResponse>
{
    public async ValueTask<VesselTrackResponse> Handle(GetVesselTrackQuery request, CancellationToken cancellationToken)
    {
        var vessel = await db.Vessels.AsNoTracking().FirstOrDefaultAsync(v => v.Id == request.VesselId, cancellationToken)
            ?? throw new NotFoundException(nameof(Vessel), request.VesselId);

        var points = await db.VesselPositionEvents
            .AsNoTracking()
            .Where(p => p.VesselId == request.VesselId)
            .OrderByDescending(p => p.RecordedAt)
            .Take(Math.Clamp(request.MaxPoints, 1, 2000))
            .Select(p => new { p.RecordedAt, p.Position, p.SpeedKnots, p.HeadingDegrees })
            .ToListAsync(cancellationToken);

        var track = points
            .AsEnumerable()
            .Reverse()
            .Select(p => new TrackPointResponse(p.RecordedAt, p.Position.Y, p.Position.X, p.SpeedKnots, p.HeadingDegrees))
            .ToList();
        return new VesselTrackResponse(vessel.Id, vessel.Name, vessel.DeclaredType, track);
    }
}

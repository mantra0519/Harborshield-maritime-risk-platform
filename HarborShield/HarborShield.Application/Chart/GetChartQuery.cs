using HarborShield.Application.Common.Interfaces;
using HarborShield.Contracts.Chart;
using HarborShield.Domain.RiskCases;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Application.Chart;

public record GetChartQuery(int PointsPerVessel = 48, int MaxCases = 40) : IRequest<ChartResponse>;

public class GetChartQueryHandler(IApplicationDbContext db, TimeProvider clock) : IRequestHandler<GetChartQuery, ChartResponse>
{
    private static readonly TimeSpan TrackHorizon = TimeSpan.FromDays(3);

    public async ValueTask<ChartResponse> Handle(GetChartQuery request, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var since = now - TrackHorizon;

        var vessels = await db.Vessels.AsNoTracking()
            .Select(v => new { v.Id, v.Name, v.Mmsi, v.DeclaredType })
            .ToListAsync(cancellationToken);

        var positions = await db.VesselPositionEvents.AsNoTracking()
            .Where(p => p.RecordedAt >= since)
            .OrderBy(p => p.VesselId).ThenByDescending(p => p.RecordedAt)
            .Select(p => new { p.VesselId, p.RecordedAt, p.Position, p.SpeedKnots, p.HeadingDegrees })
            .ToListAsync(cancellationToken);

        var openCases = await db.RiskCases.AsNoTracking()
            .Where(r => r.Status != RiskCaseStatus.Resolved)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(cancellationToken);

        var zones = await db.RestrictedZones.AsNoTracking().Where(z => z.IsActive).ToListAsync(cancellationToken);

        var names = vessels.ToDictionary(v => v.Id, v => v.Name);
        var worstByVessel = openCases
            .GroupBy(c => c.VesselId)
            .ToDictionary(g => g.Key, g => g.Max(c => c.Severity).ToString());

        var tracks = positions
            .GroupBy(p => p.VesselId)
            .ToDictionary(g => g.Key, g => g.Take(request.PointsPerVessel).Reverse()
                .Select(p => new[] { Math.Round(p.Position.X, 5), Math.Round(p.Position.Y, 5), p.SpeedKnots, p.HeadingDegrees, p.RecordedAt.ToUnixTimeSeconds() })
                .ToList());

        var chartVessels = vessels
            .Where(v => tracks.ContainsKey(v.Id))
            .Select(v => new ChartVessel(v.Id, v.Name, v.Mmsi, v.DeclaredType, worstByVessel.GetValueOrDefault(v.Id), tracks[v.Id]))
            .ToList();

        var chartCases = openCases.Take(request.MaxCases)
            .Select(c => new ChartCase(c.Id, c.VesselId, names.GetValueOrDefault(c.VesselId, "Unknown"), c.CaseType.ToString(),
                c.Severity.ToString(), c.Source.ToString(), c.RiskScore, c.Reasons.FirstOrDefault() ?? "", c.CreatedAt))
            .ToList();

        var chartZones = zones
            .Select(z => new ChartZone(z.Name, z.Area.ExteriorRing.Coordinates.Select(c => new[] { c.X, c.Y }).ToList()))
            .ToList();

        var stats = new ChartStats(
            vessels.Count,
            positions.Count(p => p.RecordedAt >= now.AddHours(-24)),
            openCases.Count,
            openCases.GroupBy(c => c.Source.ToString()).ToDictionary(g => g.Key, g => g.Count()));

        return new ChartResponse(now, stats, chartVessels, chartZones, chartCases);
    }
}

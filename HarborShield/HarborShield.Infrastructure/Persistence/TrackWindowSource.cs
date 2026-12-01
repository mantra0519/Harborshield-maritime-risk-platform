using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Domain.Vessels;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Infrastructure.Persistence;

public sealed class TrackWindowSource(HarborShieldDbContext db) : ITrackWindowSource
{
    public async Task<IReadOnlyList<VesselPositionEvent>> GetWindowAsync(Guid vesselId, DateTimeOffset upTo, CancellationToken cancellationToken)
    {
        var from = upTo - TrackWindow.Lookback;

        var newestFirst = await db.VesselPositionEvents
            .FromSql($"""
                SELECT DISTINCT ON (b.bucket) p.*
                FROM vessel_position_events p
                CROSS JOIN LATERAL (SELECT date_bin({TrackWindow.Bucket}, p."RecordedAt", TIMESTAMPTZ '2000-01-01 00:00:00+00') AS bucket) b
                WHERE p."VesselId" = {vesselId} AND p."RecordedAt" <= {upTo} AND p."RecordedAt" > {from}
                ORDER BY b.bucket DESC, p."RecordedAt"
                LIMIT {TrackWindow.Points}
                """)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        newestFirst.Reverse();
        return TrackWindow.CurrentVoyage(newestFirst);
    }
}

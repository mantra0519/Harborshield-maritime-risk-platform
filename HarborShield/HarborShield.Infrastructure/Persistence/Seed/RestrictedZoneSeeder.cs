using HarborShield.Domain.Zones;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace HarborShield.Infrastructure.Persistence.Seed;

public static class RestrictedZoneSeeder
{
    private static readonly GeometryFactory GeometryFactory =
        NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    private static readonly (string Name, double MinLon, double MinLat, double MaxLon, double MaxLat)[] Zones =
    [
        ("Gulf of Aden High-Risk Corridor", 43, 11, 49, 14.5),
        ("Exercise Area Juliet (simulated), Gulf of Mexico", -91.6, 27.6, -90.4, 28.4),
        ("Security Zone Sierra (simulated), Southern California Bight", -119.2, 33.1, -118.6, 33.5),
        ("Closure Area Kilo (simulated), Mid-Atlantic", -73.6, 38.9, -72.9, 39.4)
    ];

    public static async Task SeedAsync(HarborShieldDbContext db, CancellationToken cancellationToken = default)
    {
        var existing = await db.RestrictedZones.Select(z => z.Name).ToListAsync(cancellationToken);

        foreach (var (name, minLon, minLat, maxLon, maxLat) in Zones.Where(z => !existing.Contains(z.Name)))
        {
            var box = GeometryFactory.CreatePolygon(
            [
                new Coordinate(minLon, minLat),
                new Coordinate(maxLon, minLat),
                new Coordinate(maxLon, maxLat),
                new Coordinate(minLon, maxLat),
                new Coordinate(minLon, minLat)
            ]);
            db.RestrictedZones.Add(RestrictedZone.Create(name, box));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

using FluentAssertions;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Domain.Vessels;
using HarborShield.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace HarborShield.IntegrationTests.Vessels;

public class TrackWindowSourceTests(HarborShieldApiFactory factory) : IClassFixture<HarborShieldApiFactory>
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 3, 17, TimeSpan.Zero);

    private async Task<Guid> SeedAsync(IEnumerable<DateTimeOffset> stamps)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<HarborShieldDbContext>();

        var vessel = Vessel.Create($"IMO-{Guid.NewGuid():N}"[..12], "MV Window Test", "Panama");
        db.Vessels.Add(vessel);
        db.VesselPositionEvents.AddRange(stamps.Select((t, i) =>
            VesselPositionEvent.Create(vessel.Id, 29 + i * 1e-4, -90, 10, 90, null, t)));
        await db.SaveChangesAsync();
        return vessel.Id;
    }

    private async Task<IReadOnlyList<VesselPositionEvent>> WindowAsync(Guid vesselId, DateTimeOffset upTo)
    {
        using var scope = factory.Services.CreateScope();
        var source = scope.ServiceProvider.GetRequiredService<ITrackWindowSource>();
        return await source.GetWindowAsync(vesselId, upTo, CancellationToken.None);
    }

    [Fact]
    public async Task DenseReports_CollapseToFirstPointOfEachFiveMinuteBucket()
    {
        var stamps = Enumerable.Range(0, 400).Select(i => Start.AddSeconds(37 * i)).ToList();
        var vesselId = await SeedAsync(stamps);

        var window = await WindowAsync(vesselId, stamps[^1]);

        window.Should().HaveCount(TrackWindow.Points);
        window.Select(p => p.RecordedAt).Should().BeInAscendingOrder();
        var expected = stamps
            .GroupBy(t => t.ToUnixTimeSeconds() / 300)
            .Select(g => g.Min())
            .TakeLast(TrackWindow.Points);
        window.Select(p => p.RecordedAt).Should().Equal(expected);
    }

    [Fact]
    public async Task VoyageGap_ExcludesPositionsBeforeTheGap()
    {
        var before = Enumerable.Range(0, 40).Select(i => Start.AddMinutes(5 * i));
        var after = Enumerable.Range(0, 10).Select(i => Start.AddMinutes(5 * 39 + 180 + 5 * i));
        var stamps = before.Concat(after).ToList();
        var vesselId = await SeedAsync(stamps);

        var window = await WindowAsync(vesselId, stamps[^1]);

        window.Should().HaveCount(10);
        TrackWindow.IsFull(window).Should().BeFalse();
    }

    [Fact]
    public async Task PositionsAfterUpTo_AreIgnored()
    {
        var stamps = Enumerable.Range(0, 40).Select(i => Start.AddMinutes(5 * i)).ToList();
        var vesselId = await SeedAsync(stamps);

        var window = await WindowAsync(vesselId, stamps[20]);

        window.Should().HaveCount(21);
        window[^1].RecordedAt.Should().Be(stamps[20]);
    }
}

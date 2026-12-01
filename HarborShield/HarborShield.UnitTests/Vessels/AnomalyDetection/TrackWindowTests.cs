using FluentAssertions;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Domain.Vessels;

namespace HarborShield.UnitTests.Vessels.AnomalyDetection;

public class TrackWindowTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private readonly Guid _vesselId = Guid.NewGuid();

    private List<VesselPositionEvent> Buckets(params double[] minutesFromStart) =>
        minutesFromStart
            .Select(m => VesselPositionEvent.Create(_vesselId, 29, -90, 10, 90, null, Start.AddMinutes(m)))
            .ToList();

    [Fact]
    public void CurrentVoyage_ContiguousBuckets_KeepsAll()
    {
        var buckets = Buckets(Enumerable.Range(0, TrackWindow.Points).Select(i => i * 5.0).ToArray());

        var window = TrackWindow.CurrentVoyage(buckets);

        window.Should().HaveCount(TrackWindow.Points);
        TrackWindow.IsFull(window).Should().BeTrue();
    }

    [Fact]
    public void CurrentVoyage_GapLongerThanTwoHours_StartsAfterTheGap()
    {
        var buckets = Buckets(0, 5, 10, 10 + 121, 10 + 126);

        var window = TrackWindow.CurrentVoyage(buckets);

        window.Select(p => p.RecordedAt).Should().Equal(Start.AddMinutes(131), Start.AddMinutes(136));
        TrackWindow.IsFull(window).Should().BeFalse();
    }

    [Fact]
    public void CurrentVoyage_GapOfExactlyTwoHours_StaysInTheSameVoyage()
    {
        var buckets = Buckets(0, 120, 125);

        TrackWindow.CurrentVoyage(buckets).Should().HaveCount(3);
    }

    [Fact]
    public void CurrentVoyage_Empty_ReturnsEmpty()
    {
        TrackWindow.CurrentVoyage([]).Should().BeEmpty();
    }
}

using HarborShield.Domain.Vessels;

namespace HarborShield.Application.Vessels.AnomalyDetection;

public static class TrackWindow
{
    public const int Points = 32;
    public static readonly TimeSpan Bucket = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan MaxGap = TimeSpan.FromHours(2);
    public static readonly TimeSpan Lookback = TimeSpan.FromHours(12);

    public static IReadOnlyList<VesselPositionEvent> CurrentVoyage(IReadOnlyList<VesselPositionEvent> bucketsOldestFirst)
    {
        var start = bucketsOldestFirst.Count - 1;
        while (start > 0 && bucketsOldestFirst[start].RecordedAt - bucketsOldestFirst[start - 1].RecordedAt <= MaxGap)
            start--;

        return bucketsOldestFirst.Skip(Math.Max(start, 0)).ToList();
    }

    public static bool IsFull(IReadOnlyList<VesselPositionEvent> window) => window.Count == Points;
}

namespace HarborShield.Application.Vessels.AnomalyDetection;

public static class VesselAnomalyThresholds
{
    public const double MaxPlausibleSpeedKnots = 40;

    public const double ImpliedSpeedMultiplierThreshold = 2.5;

    public const double MinDistanceForSpeedCheckKm = 1.0;

    public const double MinImpliedSpeedKnotsToFlag = 5.0;

    public static readonly TimeSpan TrackingGapThreshold = TimeSpan.FromHours(4);
}

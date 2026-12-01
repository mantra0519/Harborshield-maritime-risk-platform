namespace HarborShield.Application.Vessels.TrackModel;

public interface ITrackModelClient
{
    Task<TrackModelVerdict?> ScoreAsync(TrackScoringRequest request, CancellationToken cancellationToken);
}

public record TrackPoint(DateTimeOffset Timestamp, double Latitude, double Longitude, double SpeedKnots, double CourseDegrees);

public record TrackScoringRequest(string VesselRef, string? DeclaredType, IReadOnlyList<TrackPoint> Points);

public record FeatureContribution(string Feature, double Value, double Contribution);

public record TrackModelVerdict(
    string ModelVersion,
    double AnomalyScore,
    double Threshold,
    bool IsAnomalous,
    IReadOnlyList<FeatureContribution> TopFeatures,
    string? PredictedType,
    double? TypeConfidence);

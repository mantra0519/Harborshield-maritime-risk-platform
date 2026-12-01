namespace HarborShield.Contracts.Vessels;

public record TrackPointResponse(DateTimeOffset RecordedAt, double Latitude, double Longitude, double SpeedKnots, double HeadingDegrees);

public record VesselTrackResponse(Guid VesselId, string Name, string? DeclaredType, IReadOnlyList<TrackPointResponse> Points);

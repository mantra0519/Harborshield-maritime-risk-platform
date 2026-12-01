namespace HarborShield.Contracts.Vessels;

public record VesselResponse(
    Guid Id,
    string ImoNumber,
    string Name,
    string FlagCountry,
    string? DeclaredType,
    int? Mmsi,
    DateTimeOffset CreatedAt);

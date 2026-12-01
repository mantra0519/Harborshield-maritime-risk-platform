namespace HarborShield.Contracts.Vessels;

public record RegisterVesselRequest(string ImoNumber, string Name, string FlagCountry, string? DeclaredType = null, int? Mmsi = null);

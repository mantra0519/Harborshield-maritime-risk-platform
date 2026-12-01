namespace HarborShield.Contracts.Chart;

public record ChartVessel(
    Guid Id,
    string Name,
    int? Mmsi,
    string? DeclaredType,
    string? OpenCaseSeverity,
    IReadOnlyList<double[]> Track);

public record ChartZone(string Name, IReadOnlyList<double[]> Ring);

public record ChartCase(
    Guid Id,
    Guid VesselId,
    string VesselName,
    string CaseType,
    string Severity,
    string Source,
    int RiskScore,
    string Headline,
    DateTimeOffset CreatedAt);

public record ChartStats(int Vessels, int PositionsLast24H, int OpenCases, IReadOnlyDictionary<string, int> OpenBySource);

public record ChartResponse(
    DateTimeOffset GeneratedAt,
    ChartStats Stats,
    IReadOnlyList<ChartVessel> Vessels,
    IReadOnlyList<ChartZone> Zones,
    IReadOnlyList<ChartCase> Cases);

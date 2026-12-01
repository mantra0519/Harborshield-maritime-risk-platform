namespace HarborShield.Domain.Vessels;

public static class VesselTypes
{
    public const string Cargo = "cargo";
    public const string Tanker = "tanker";
    public const string Fishing = "fishing";
    public const string Passenger = "passenger";
    public const string Tug = "tug";
    public const string Pleasure = "pleasure";

    public static readonly IReadOnlySet<string> All = new HashSet<string> { Cargo, Tanker, Fishing, Passenger, Tug, Pleasure };
}

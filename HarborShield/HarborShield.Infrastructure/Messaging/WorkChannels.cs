namespace HarborShield.Infrastructure.Messaging;

public static class WorkChannels
{
    public const string Positions = "hs_positions";
    public const string Vessels = "hs_vessels";
    public const string RiskCases = "hs_risk_cases";
    public const string Webhooks = "hs_webhooks";

    public static readonly IReadOnlyList<string> All = [Positions, Vessels, RiskCases, Webhooks];
}

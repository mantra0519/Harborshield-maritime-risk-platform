using HarborShield.Domain.RiskCases;

namespace HarborShield.Application.RiskCases;

public static class RiskCaseText
{
    public static string ForEmbedding(RiskCase riskCase) =>
        $"{riskCase.CaseType} ({riskCase.Severity}, score {riskCase.RiskScore}, via {riskCase.Source}): {string.Join("; ", riskCase.Reasons)}";
}

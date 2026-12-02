using System.Text.RegularExpressions;

namespace HarborShield.Api.Pages;

public static partial class CaseLabels
{
    public static string For(string caseType) => caseType switch
    {
        "RouteDeviation" => "Speed mismatch",
        _ => Words().Replace(caseType, " $1")
    };

    [GeneratedRegex("(?<=[a-z])([A-Z])")]
    private static partial Regex Words();
}

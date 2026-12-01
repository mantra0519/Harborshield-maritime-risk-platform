using System.Text.RegularExpressions;
using HarborShield.Application.Common.Exceptions;
using HarborShield.Application.RiskCases.Queries.ExplainRiskCase;
using HarborShield.Application.RiskCases.Queries.GetRiskCaseById;
using HarborShield.Application.Vessels.Queries.GetVesselById;
using HarborShield.Application.Vessels.Queries.GetVesselTrack;
using HarborShield.Contracts.RiskCases;
using HarborShield.Contracts.Vessels;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HarborShield.Api.Pages.RiskCases;

public partial class DetailsModel(IMediator mediator) : PageModel
{
    public RiskCaseResponse RiskCase { get; private set; } = default!;
    public VesselResponse Vessel { get; private set; } = default!;
    public VesselTrackResponse Track { get; private set; } = default!;
    public IReadOnlyList<(string Feature, string Value, double Share)> Contributions { get; private set; } = [];
    public IReadOnlyList<string> PlainReasons { get; private set; } = [];

    public async Task<IActionResult> OnGetAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            RiskCase = await mediator.Send(new GetRiskCaseByIdQuery(id), cancellationToken);
        }
        catch (NotFoundException)
        {
            return NotFound();
        }

        Vessel = await mediator.Send(new GetVesselByIdQuery(RiskCase.VesselId), cancellationToken);
        Track = await mediator.Send(new GetVesselTrackQuery(RiskCase.VesselId, 96), cancellationToken);

        var contributions = new List<(string, string, double)>();
        var plain = new List<string>();
        foreach (var reason in RiskCase.Reasons)
        {
            var match = ContributionPattern().Match(reason);
            if (match.Success)
                contributions.Add((match.Groups["f"].Value, match.Groups["v"].Value, double.Parse(match.Groups["p"].Value) / 100));
            else
                plain.Add(reason);
        }

        Contributions = contributions;
        PlainReasons = plain;
        return Page();
    }

    public async Task<IActionResult> OnPostExplainAsync(Guid id, CancellationToken cancellationToken)
    {
        await mediator.Send(new ExplainRiskCaseQuery(id), cancellationToken);
        return RedirectToPage(new { id });
    }

    [GeneratedRegex(@"^(?<f>[a-z0-9 ]+) = (?<v>[-0-9.,eE+]+) \(contribution (?<p>\d+)\s?%\)$")]
    private static partial Regex ContributionPattern();
}

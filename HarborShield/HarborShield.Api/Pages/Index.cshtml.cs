using HarborShield.Application.Chart;
using HarborShield.Contracts.Chart;
using Mediator;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HarborShield.Api.Pages;

public class IndexModel(IMediator mediator) : PageModel
{
    public ChartResponse Chart { get; private set; } = default!;

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        Chart = await mediator.Send(new GetChartQuery(), cancellationToken);
    }

    public async Task<IActionResult> OnGetDataAsync(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        return new JsonResult(await mediator.Send(new GetChartQuery(), cancellationToken));
    }
}

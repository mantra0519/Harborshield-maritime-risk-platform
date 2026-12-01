using System.Text.Json;
using HarborShield.Infrastructure.ExternalServices;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace HarborShield.Api.Pages;

public class ModelModel(ModelReportClient reports) : PageModel
{
    public JsonElement? Card { get; private set; }
    public JsonElement? Drift { get; private set; }

    public async Task OnGetAsync(CancellationToken cancellationToken)
    {
        using var card = await reports.GetModelCardAsync(cancellationToken);
        using var drift = await reports.GetDriftAsync(cancellationToken);
        Card = card?.RootElement.Clone();
        Drift = drift?.RootElement.Clone();
    }

    public async Task<IActionResult> OnGetFigureAsync(string name, CancellationToken cancellationToken)
    {
        var bytes = await reports.GetFigureAsync(name, cancellationToken);
        if (bytes is null)
            return NotFound();
        Response.Headers.CacheControl = "public, max-age=3600";
        return File(bytes, "image/png");
    }
}

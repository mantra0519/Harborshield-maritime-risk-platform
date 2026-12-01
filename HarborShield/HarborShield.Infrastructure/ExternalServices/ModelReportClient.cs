using System.Net.Http.Json;
using System.Text.Json;

namespace HarborShield.Infrastructure.ExternalServices;

public sealed class ModelReportClient(HttpClient http)
{
    public async Task<JsonDocument?> GetModelCardAsync(CancellationToken cancellationToken) => await GetJsonAsync("v1/model", cancellationToken);

    public async Task<JsonDocument?> GetDriftAsync(CancellationToken cancellationToken) => await GetJsonAsync("v1/drift", cancellationToken);

    public async Task<byte[]?> GetFigureAsync(string name, CancellationToken cancellationToken)
    {
        if (name.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.')) || !name.EndsWith(".png"))
            return null;
        try
        {
            return await http.GetByteArrayAsync($"v1/reports/figures/{name}", cancellationToken);
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var stream = await http.GetStreamAsync(path, cancellationToken);
            return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }
}

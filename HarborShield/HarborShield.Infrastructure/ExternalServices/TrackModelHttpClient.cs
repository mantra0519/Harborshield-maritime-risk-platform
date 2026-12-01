using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using HarborShield.Application.Vessels.TrackModel;
using HarborShield.Infrastructure.Telemetry;
using Microsoft.Extensions.Logging;

namespace HarborShield.Infrastructure.ExternalServices;

public sealed class TrackModelHttpClient(HttpClient http, ILogger<TrackModelHttpClient> logger) : ITrackModelClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
    };

    public async Task<TrackModelVerdict?> ScoreAsync(TrackScoringRequest request, CancellationToken cancellationToken)
    {
        using var activity = HarborShieldMetrics.ActivitySource.StartActivity("track_model.score");
        activity?.SetTag("track.points", request.Points.Count);
        var started = Stopwatch.GetTimestamp();
        var outcome = "ok";

        try
        {
            using var response = await http.PostAsJsonAsync("v1/tracks/score", request, Json, cancellationToken);
            response.EnsureSuccessStatusCode();
            var verdict = await response.Content.ReadFromJsonAsync<TrackModelVerdict>(Json, cancellationToken);
            activity?.SetTag("model.version", verdict?.ModelVersion);
            return verdict;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            outcome = "degraded";
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            logger.LogWarning("Track model call failed ({Error}); falling back to rules", ex.GetType().Name);
            return null;
        }
        finally
        {
            HarborShieldMetrics.ModelCalls.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
            HarborShieldMetrics.ModelLatency.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds);
        }
    }
}

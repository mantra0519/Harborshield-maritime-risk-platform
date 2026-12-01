using System.ComponentModel;
using HarborShield.Application.RiskCases.Commands.ResolveRiskCase;
using HarborShield.Application.RiskCases.Queries.ExplainRiskCase;
using HarborShield.Application.RiskCases.Queries.GetRiskCaseById;
using HarborShield.Application.RiskCases.Queries.ListRiskCases;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Application.Vessels.Queries.GetVesselById;
using HarborShield.Application.Vessels.Queries.GetVesselTrack;
using HarborShield.Application.Vessels.TrackModel;
using HarborShield.Contracts.RiskCases;
using HarborShield.Contracts.Vessels;
using HarborShield.Domain.RiskCases;
using Mediator;
using ModelContextProtocol.Server;

namespace HarborShield.Api.Mcp;

[McpServerToolType]
public sealed class RiskInvestigationTools(IMediator mediator, ITrackModelClient trackModel, ITrackWindowSource trackWindows)
{
    [McpServerTool(Name = "list_open_cases", ReadOnly = true)]
    [Description("Lists unresolved maritime risk cases, newest first, optionally filtered by minimum severity.")]
    public async Task<IReadOnlyList<RiskCaseResponse>> ListOpenCases(
        [Description("Minimum severity: Low, Medium, High or Critical")] RiskSeverity? minSeverity = null,
        [Description("Maximum number of cases to return (1-50)")] int limit = 20,
        CancellationToken cancellationToken = default)
    {
        var open = await mediator.Send(new ListRiskCasesQuery(RiskCaseStatus.Open), cancellationToken);
        return open
            .Where(c => minSeverity is null || Enum.Parse<RiskSeverity>(c.Severity) >= minSeverity)
            .OrderByDescending(c => c.CreatedAt)
            .Take(Math.Clamp(limit, 1, 50))
            .ToList();
    }

    [McpServerTool(Name = "get_case", ReadOnly = true)]
    [Description("Returns a risk case with its reasons, detection source, model version and the vessel it concerns.")]
    public async Task<object> GetCase([Description("Risk case id")] Guid caseId, CancellationToken cancellationToken)
    {
        var riskCase = await mediator.Send(new GetRiskCaseByIdQuery(caseId), cancellationToken);
        var vessel = await mediator.Send(new GetVesselByIdQuery(riskCase.VesselId), cancellationToken);
        return new { riskCase, vessel };
    }

    [McpServerTool(Name = "get_vessel_track", ReadOnly = true)]
    [Description("Returns the most recent AIS positions for a vessel in chronological order.")]
    public Task<VesselTrackResponse> GetVesselTrack(
        [Description("Vessel id")] Guid vesselId,
        [Description("Number of most recent points (1-500)")] int maxPoints = 64,
        CancellationToken cancellationToken = default) =>
        mediator.Send(new GetVesselTrackQuery(vesselId, Math.Clamp(maxPoints, 1, 500)), cancellationToken).AsTask();

    [McpServerTool(Name = "score_vessel_track", ReadOnly = true)]
    [Description("Runs the deployed track model on a vessel's latest 32 five-minute positions and returns the anomaly score, threshold, top contributing features and the vessel type its movement resembles.")]
    public async Task<object> ScoreVesselTrack([Description("Vessel id")] Guid vesselId, CancellationToken cancellationToken)
    {
        var latest = await mediator.Send(new GetVesselTrackQuery(vesselId, 1), cancellationToken);
        if (latest.Points.Count == 0)
            return new { error = "The vessel has no positions." };

        var window = await trackWindows.GetWindowAsync(vesselId, latest.Points[^1].RecordedAt, cancellationToken);
        if (!TrackWindow.IsFull(window))
            return new { error = $"The model needs {TrackWindow.Points} consecutive five-minute positions in the current voyage; this vessel has {window.Count}." };

        var verdict = await trackModel.ScoreAsync(
            AnomalyScoringPipeline.BuildRequest(vesselId.ToString(), latest.DeclaredType, window),
            cancellationToken);

        return verdict is null ? new { error = "Track model is unavailable; rule-based detection is still active." } : verdict;
    }

    [McpServerTool(Name = "explain_case", ReadOnly = true)]
    [Description("Generates (or returns the cached) plain-language explanation of a risk case, grounded in similar historical cases.")]
    public async Task<string> ExplainCase([Description("Risk case id")] Guid caseId, CancellationToken cancellationToken) =>
        await mediator.Send(new ExplainRiskCaseQuery(caseId), cancellationToken);

    [McpServerTool(Name = "resolve_case", Destructive = false, Idempotent = false)]
    [Description("Resolves a risk case with analyst notes. Only call this when a human analyst has confirmed the resolution.")]
    public async Task<RiskCaseResponse> ResolveCase(
        [Description("Risk case id")] Guid caseId,
        [Description("Resolution notes explaining the outcome")] string notes,
        CancellationToken cancellationToken) =>
        await mediator.Send(new ResolveRiskCaseCommand(caseId, notes), cancellationToken);
}

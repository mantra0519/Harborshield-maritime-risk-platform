using HarborShield.Application.Common.Interfaces;
using HarborShield.Application.Vessels.TrackModel;
using HarborShield.Domain.RiskCases;
using HarborShield.Domain.Vessels;
using HarborShield.Domain.Zones;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HarborShield.Application.Vessels.AnomalyDetection;

public sealed class AnomalyScoringPipeline(
    IApplicationDbContext db,
    VesselAnomalyDetector rules,
    ITrackModelClient model,
    TimeProvider clock,
    ILogger<AnomalyScoringPipeline> logger)
{
    public const int HistoryWindow = 32;
    public const int MinPointsForModel = HistoryWindow;
    public const double IdentityMismatchMinConfidence = 0.8;
    public static readonly TimeSpan CoalescingWindow = TimeSpan.FromHours(6);

    public async Task<IReadOnlyList<DetectedAnomaly>> ScoreAsync(
        VesselPositionEvent current,
        IReadOnlyList<VesselPositionEvent> historyNewestFirst,
        IReadOnlyList<RestrictedZone> activeZones,
        CancellationToken cancellationToken)
    {
        var findings = rules.Detect(current, historyNewestFirst.FirstOrDefault(), activeZones).ToList();

        if (historyNewestFirst.Count + 1 >= MinPointsForModel)
        {
            var vessel = await db.Vessels.AsNoTracking().FirstAsync(v => v.Id == current.VesselId, cancellationToken);
            var verdict = await model.ScoreAsync(BuildRequest(vessel, current, historyNewestFirst), cancellationToken);

            if (verdict is null)
                logger.LogDebug("Track model unavailable for vessel {VesselId}; rules only", current.VesselId);
            else
                findings.AddRange(Interpret(verdict, vessel, findings));
        }

        return await CoalesceAsync(current.VesselId, findings, cancellationToken);
    }

    private static TrackScoringRequest BuildRequest(Vessel vessel, VesselPositionEvent current, IReadOnlyList<VesselPositionEvent> history)
    {
        var points = history
            .Reverse()
            .Append(current)
            .Select(p => new TrackPoint(p.RecordedAt, p.Position.Y, p.Position.X, p.SpeedKnots, p.HeadingDegrees))
            .ToList();

        return new TrackScoringRequest(vessel.Mmsi?.ToString() ?? vessel.Id.ToString(), vessel.DeclaredType, points);
    }

    public static IEnumerable<DetectedAnomaly> Interpret(TrackModelVerdict verdict, Vessel vessel, IReadOnlyList<DetectedAnomaly> ruleFindings)
    {
        var rulesAlreadyExplainMovement = ruleFindings.Any(f => f.CaseType is RiskCaseType.RouteDeviation or RiskCaseType.TrackingGap);

        if (verdict.IsAnomalous && !rulesAlreadyExplainMovement)
        {
            var margin = verdict.AnomalyScore / Math.Max(verdict.Threshold, 1e-9);
            var severity = margin switch
            {
                >= 2.0 => RiskSeverity.High,
                >= 1.3 => RiskSeverity.Medium,
                _ => RiskSeverity.Low
            };

            var reasons = new List<string> { $"Movement pattern scored {verdict.AnomalyScore:F3} against a threshold of {verdict.Threshold:F3}" };
            reasons.AddRange(verdict.TopFeatures.Take(3).Select(f => $"{Humanize(f.Feature)} = {f.Value:G4} (contribution {f.Contribution:P0})"));

            yield return new DetectedAnomaly(
                RiskCaseType.BehaviouralAnomaly,
                severity,
                (int)Math.Clamp(40 + (margin - 1) * 40, 40, 85),
                reasons,
                DetectionSource.Model,
                verdict.ModelVersion);
        }

        if (vessel.DeclaredType is not null
            && verdict.PredictedType is not null
            && verdict.TypeConfidence >= IdentityMismatchMinConfidence
            && !string.Equals(vessel.DeclaredType, verdict.PredictedType, StringComparison.OrdinalIgnoreCase))
        {
            yield return new DetectedAnomaly(
                RiskCaseType.IdentityMismatch,
                RiskSeverity.Medium,
                (int)Math.Round(50 + verdict.TypeConfidence.Value * 30),
                [$"Declared as {vessel.DeclaredType} but moves like a {verdict.PredictedType} ({verdict.TypeConfidence:P0} confidence)"],
                DetectionSource.Model,
                verdict.ModelVersion);
        }
    }

    private async Task<IReadOnlyList<DetectedAnomaly>> CoalesceAsync(Guid vesselId, List<DetectedAnomaly> findings, CancellationToken cancellationToken)
    {
        if (findings.Count == 0)
            return findings;

        var since = clock.GetUtcNow() - CoalescingWindow;
        var types = findings.Select(f => f.CaseType).Distinct().ToList();

        var recentlyOpened = await db.RiskCases
            .AsNoTracking()
            .Where(r => r.VesselId == vesselId
                && r.Status != RiskCaseStatus.Resolved
                && r.CreatedAt >= since
                && types.Contains(r.CaseType))
            .Select(r => r.CaseType)
            .Distinct()
            .ToListAsync(cancellationToken);

        return findings.Where(f => !recentlyOpened.Contains(f.CaseType)).ToList();
    }

    private static string Humanize(string feature) => feature.Replace('_', ' ');
}

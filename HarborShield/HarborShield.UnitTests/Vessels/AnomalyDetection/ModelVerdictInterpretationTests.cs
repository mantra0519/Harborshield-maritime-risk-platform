using FluentAssertions;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Application.Vessels.TrackModel;
using HarborShield.Domain.RiskCases;
using HarborShield.Domain.Vessels;

namespace HarborShield.UnitTests.Vessels.AnomalyDetection;

public class ModelVerdictInterpretationTests
{
    private static TrackModelVerdict Verdict(double score, double threshold = 0.5, string? predicted = null, double? confidence = null) =>
        new("track-v1", score, threshold, score >= threshold,
            [new FeatureContribution("max_implied_speed_kn", 61.2, 0.55)], predicted, confidence);

    [Fact]
    public void AnomalousVerdict_OpensBehaviouralCaseWithModelProvenance()
    {
        var vessel = Vessel.Create("IMO1", "Test", "PA", VesselTypes.Cargo);

        var findings = AnomalyScoringPipeline.Interpret(Verdict(1.1), vessel, []).ToList();

        findings.Should().ContainSingle();
        findings[0].CaseType.Should().Be(RiskCaseType.BehaviouralAnomaly);
        findings[0].Source.Should().Be(DetectionSource.Model);
        findings[0].ModelVersion.Should().Be("track-v1");
        findings[0].Severity.Should().Be(RiskSeverity.High);
        findings[0].Reasons.Should().Contain(r => r.Contains("max implied speed kn"));
    }

    [Fact]
    public void AnomalousVerdict_IsSuppressedWhenRulesAlreadyExplainTheMovement()
    {
        var vessel = Vessel.Create("IMO1", "Test", "PA");
        var ruleFinding = new DetectedAnomaly(RiskCaseType.RouteDeviation, RiskSeverity.High, 80, ["teleport"]);

        AnomalyScoringPipeline.Interpret(Verdict(0.9), vessel, [ruleFinding]).Should().BeEmpty();
    }

    [Fact]
    public void ConfidentTypeDisagreement_OpensIdentityMismatch()
    {
        var vessel = Vessel.Create("IMO1", "Test", "PA", VesselTypes.Fishing);

        var findings = AnomalyScoringPipeline.Interpret(Verdict(0.1, predicted: VesselTypes.Tanker, confidence: 0.91), vessel, []).ToList();

        findings.Should().ContainSingle(f => f.CaseType == RiskCaseType.IdentityMismatch);
    }

    [Fact]
    public void LowConfidenceTypeDisagreement_IsIgnored()
    {
        var vessel = Vessel.Create("IMO1", "Test", "PA", VesselTypes.Fishing);

        AnomalyScoringPipeline.Interpret(Verdict(0.1, predicted: VesselTypes.Tanker, confidence: 0.6), vessel, []).Should().BeEmpty();
    }
}

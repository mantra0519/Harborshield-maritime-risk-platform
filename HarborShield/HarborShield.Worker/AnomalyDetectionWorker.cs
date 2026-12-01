using HarborShield.Application.RiskCases.Commands.CreateRiskCase;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Persistence.Queues;
using HarborShield.Worker.Processing;
using Mediator;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Worker;

public sealed class AnomalyDetectionWorker(
    IServiceScopeFactory scopeFactory,
    WorkSignal signal,
    ILogger<AnomalyDetectionWorker> logger) : QueueWorker(scopeFactory, signal, logger)
{
    private const int BatchSize = 50;

    protected override string Channel => WorkChannels.Positions;

    protected override async Task<int> ProcessBatchAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<HarborShieldDbContext>();
        var mediator = services.GetRequiredService<IMediator>();
        var pipeline = services.GetRequiredService<AnomalyScoringPipeline>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var claimed = await db.ClaimUnprocessedPositionsAsync(BatchSize, cancellationToken);
        if (claimed.Count == 0)
            return 0;

        var activeZones = await db.RestrictedZones.AsNoTracking().Where(z => z.IsActive).ToListAsync(cancellationToken);

        foreach (var current in claimed)
        {
            var history = await db.VesselPositionEvents
                .AsNoTracking()
                .Where(p => p.VesselId == current.VesselId && p.RecordedAt < current.RecordedAt)
                .OrderByDescending(p => p.RecordedAt)
                .Take(AnomalyScoringPipeline.HistoryWindow - 1)
                .ToListAsync(cancellationToken);

            var anomalies = await pipeline.ScoreAsync(current, history, activeZones, cancellationToken);

            foreach (var anomaly in anomalies)
            {
                var riskCase = await mediator.Send(
                    new CreateRiskCaseCommand(current.VesselId, anomaly.CaseType, anomaly.Severity, anomaly.RiskScore, anomaly.Reasons.ToList(), anomaly.Source),
                    cancellationToken);

                logger.LogInformation(
                    "Opened {CaseType} case {RiskCaseId} for vessel {VesselId} via {Source}",
                    anomaly.CaseType, riskCase.Id, current.VesselId, anomaly.Source);
            }

            current.MarkProcessed();
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return claimed.Count;
    }
}

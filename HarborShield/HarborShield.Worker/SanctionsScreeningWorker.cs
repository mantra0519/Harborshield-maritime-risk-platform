using HarborShield.Application.RiskCases.Commands.CreateRiskCase;
using HarborShield.Application.Vessels.Sanctions;
using HarborShield.Domain.RiskCases;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Persistence.Queues;
using HarborShield.Worker.Processing;
using Mediator;
using Polly.CircuitBreaker;

namespace HarborShield.Worker;

public sealed class SanctionsScreeningWorker(
    IServiceScopeFactory scopeFactory,
    WorkSignal signal,
    ILogger<SanctionsScreeningWorker> logger) : QueueWorker(scopeFactory, signal, logger)
{
    private const int MaxPerBatch = 20;

    protected override string Channel => WorkChannels.Vessels;

    protected override async Task<int> ProcessBatchAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<HarborShieldDbContext>();
        var client = services.GetRequiredService<ISanctionsScreeningClient>();
        var mediator = services.GetRequiredService<IMediator>();

        var screened = 0;

        while (screened < MaxPerBatch)
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

            var vessel = await db.ClaimUnscreenedVesselAsync(cancellationToken);
            if (vessel is null)
                break;

            SanctionsScreeningResult result;
            try
            {
                result = await client.ScreenAsync(new SanctionsScreeningRequest(vessel.Name, vessel.FlagCountry), cancellationToken);
            }
            catch (BrokenCircuitException)
            {
                logger.LogWarning("Sanctions vendor circuit is open; pausing screening");
                break;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Sanctions vendor failed for vessel {VesselId}; will retry", vessel.Id);
                break;
            }

            if (result.IsMatch)
            {
                await mediator.Send(new CreateRiskCaseCommand(
                    vessel.Id,
                    RiskCaseType.SanctionsMatch,
                    RiskSeverity.Critical,
                    90,
                    [$"Vessel name matched watchlist entry '{result.MatchedEntity}' with {result.Confidence:P0} confidence"],
                    DetectionSource.SanctionsVendor), cancellationToken);
            }

            vessel.MarkScreened();
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
            screened++;
        }

        return screened;
    }
}

using System.Diagnostics;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Telemetry;

namespace HarborShield.Worker.Processing;

public abstract class QueueWorker(
    IServiceScopeFactory scopeFactory,
    WorkSignal signal,
    ILogger logger) : BackgroundService
{
    protected abstract string Channel { get; }
    protected virtual TimeSpan IdlePollInterval => TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MaxErrorBackoff = TimeSpan.FromMinutes(2);

    protected abstract Task<int> ProcessBatchAsync(IServiceProvider services, CancellationToken cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var errorBackoff = TimeSpan.FromSeconds(1);

        while (!stoppingToken.IsCancellationRequested)
        {
            int processed;
            var started = Stopwatch.GetTimestamp();

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                processed = await ProcessBatchAsync(scope.ServiceProvider, stoppingToken);
                errorBackoff = TimeSpan.FromSeconds(1);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                HarborShieldMetrics.WorkerFailures.Add(1, new KeyValuePair<string, object?>("queue", Channel));
                logger.LogError(ex, "Batch failed on queue {Queue}; backing off {Delay}", Channel, errorBackoff);
                await Task.Delay(errorBackoff, stoppingToken);
                errorBackoff = TimeSpan.FromTicks(Math.Min(errorBackoff.Ticks * 2, MaxErrorBackoff.Ticks));
                continue;
            }

            if (processed > 0)
            {
                HarborShieldMetrics.WorkerItemsProcessed.Add(processed, new KeyValuePair<string, object?>("queue", Channel));
                HarborShieldMetrics.WorkerBatchDuration.Record(
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    new KeyValuePair<string, object?>("queue", Channel));
                continue;
            }

            await signal.WaitAsync(Channel, IdlePollInterval, stoppingToken);
        }
    }
}

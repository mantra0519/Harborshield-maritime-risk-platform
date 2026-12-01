using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace HarborShield.Infrastructure.Telemetry;

public static class HarborShieldMetrics
{
    public const string Name = "HarborShield";

    public static readonly ActivitySource ActivitySource = new(Name);
    private static readonly Meter Meter = new(Name);

    public static readonly Counter<long> WorkerItemsProcessed = Meter.CreateCounter<long>("harborshield.worker.items_processed");
    public static readonly Counter<long> WorkerFailures = Meter.CreateCounter<long>("harborshield.worker.batch_failures");
    public static readonly Histogram<double> WorkerBatchDuration = Meter.CreateHistogram<double>("harborshield.worker.batch_duration", "ms");
    public static readonly Counter<long> WebhookOutcomes = Meter.CreateCounter<long>("harborshield.webhooks.outcomes");
    public static readonly Counter<long> ModelCalls = Meter.CreateCounter<long>("harborshield.model.calls");
    public static readonly Histogram<double> ModelLatency = Meter.CreateHistogram<double>("harborshield.model.latency", "ms");
    public static readonly Counter<long> IdempotencyOutcomes = Meter.CreateCounter<long>("harborshield.idempotency.outcomes");
}

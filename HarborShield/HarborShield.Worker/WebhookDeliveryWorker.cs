using System.Text;
using HarborShield.Application.Common.Security;
using HarborShield.Infrastructure.ExternalServices;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Persistence.Queues;
using HarborShield.Infrastructure.Telemetry;
using HarborShield.Worker.Processing;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Worker;

public sealed class WebhookDeliveryWorker(
    IServiceScopeFactory scopeFactory,
    WorkSignal signal,
    IHttpClientFactory httpClientFactory,
    TimeProvider clock,
    ILogger<WebhookDeliveryWorker> logger) : QueueWorker(scopeFactory, signal, logger)
{
    private const int BatchSize = 20;

    protected override string Channel => WorkChannels.Webhooks;
    protected override TimeSpan IdlePollInterval => TimeSpan.FromSeconds(10);

    protected override async Task<int> ProcessBatchAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var db = services.GetRequiredService<HarborShieldDbContext>();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var due = await db.ClaimDueWebhookDeliveriesAsync(clock.GetUtcNow(), BatchSize, cancellationToken);
        if (due.Count == 0)
            return 0;

        var endpointIds = due.Select(d => d.WebhookEndpointId).Distinct().ToList();
        var endpoints = await db.WebhookEndpoints
            .AsNoTracking()
            .Where(w => endpointIds.Contains(w.Id))
            .ToDictionaryAsync(w => w.Id, cancellationToken);

        var http = httpClientFactory.CreateClient(WebhookDeliveryHttpClientName.Name);

        await Parallel.ForEachAsync(due, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, async (delivery, ct) =>
        {
            if (!endpoints.TryGetValue(delivery.WebhookEndpointId, out var endpoint) || !endpoint.IsActive)
            {
                delivery.DeadLetter("Endpoint removed or deactivated.", clock.GetUtcNow());
                return;
            }

            var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString();
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint.Url)
            {
                Content = new StringContent(delivery.PayloadJson, Encoding.UTF8, "application/json")
            };
            request.Headers.Add("X-HarborShield-Signature", HmacSigner.ComputeSignature(endpoint.Secret, $"{timestamp}.{delivery.PayloadJson}"));
            request.Headers.Add("X-HarborShield-Timestamp", timestamp);
            request.Headers.Add("X-HarborShield-Event", delivery.EventType);
            request.Headers.Add("X-HarborShield-Delivery-Id", delivery.Id.ToString());

            try
            {
                using var response = await http.SendAsync(request, ct);
                if (response.IsSuccessStatusCode)
                {
                    delivery.MarkDelivered(clock.GetUtcNow());
                    HarborShieldMetrics.WebhookOutcomes.Add(1, new KeyValuePair<string, object?>("outcome", "delivered"));
                    return;
                }

                Fail(delivery, $"HTTP {(int)response.StatusCode}");
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                Fail(delivery, ex.GetType().Name);
            }
        });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return due.Count;
    }

    private void Fail(Domain.Webhooks.WebhookDelivery delivery, string error)
    {
        delivery.RecordFailedAttempt(error, clock.GetUtcNow(), Random.Shared.NextDouble());
        var outcome = delivery.Status == Domain.Webhooks.WebhookDeliveryStatus.DeadLettered ? "dead_lettered" : "retry_scheduled";
        HarborShieldMetrics.WebhookOutcomes.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
        logger.LogWarning("Webhook {DeliveryId} attempt {Attempt} failed: {Error} ({Outcome})", delivery.Id, delivery.Attempts, error, outcome);
    }
}

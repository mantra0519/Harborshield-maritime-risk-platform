using HarborShield.Domain.RiskCases;
using HarborShield.Domain.Vessels;
using HarborShield.Domain.Webhooks;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Infrastructure.Persistence.Queues;

public static class WorkQueueClaims
{
    public static Task<List<VesselPositionEvent>> ClaimUnprocessedPositionsAsync(
        this HarborShieldDbContext db, int batchSize, CancellationToken cancellationToken) =>
        db.VesselPositionEvents
            .FromSql($"""
                SELECT * FROM vessel_position_events
                WHERE "ProcessedAt" IS NULL
                ORDER BY "RecordedAt"
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

    public static async Task<Vessel?> ClaimUnscreenedVesselAsync(
        this HarborShieldDbContext db, CancellationToken cancellationToken) =>
        (await db.Vessels
            .FromSql($"""
                SELECT * FROM vessels
                WHERE "ScreenedAt" IS NULL
                ORDER BY "CreatedAt"
                LIMIT 1
                FOR NO KEY UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken)).FirstOrDefault();

    public static Task<List<WebhookDelivery>> ClaimDueWebhookDeliveriesAsync(
        this HarborShieldDbContext db, DateTimeOffset now, int batchSize, CancellationToken cancellationToken) =>
        db.WebhookDeliveries
            .FromSql($"""
                SELECT * FROM webhook_deliveries
                WHERE "Status" = {nameof(WebhookDeliveryStatus.Pending)} AND "NextAttemptAt" <= {now}
                ORDER BY "NextAttemptAt"
                LIMIT {batchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);

    public static Task<List<RiskCase>> ClaimUnembeddedRiskCasesAsync(
        this HarborShieldDbContext db, int batchSize, CancellationToken cancellationToken) =>
        db.RiskCases
            .FromSql($"""
                SELECT r.* FROM risk_cases r
                WHERE NOT EXISTS (SELECT 1 FROM risk_case_embeddings e WHERE e."RiskCaseId" = r."Id")
                ORDER BY r."CreatedAt"
                LIMIT {batchSize}
                FOR UPDATE OF r SKIP LOCKED
                """)
            .ToListAsync(cancellationToken);
}

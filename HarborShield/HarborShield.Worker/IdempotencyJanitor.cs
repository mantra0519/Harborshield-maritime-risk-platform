using HarborShield.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace HarborShield.Worker;

public sealed class IdempotencyJanitor(IServiceScopeFactory scopeFactory, TimeProvider clock, ILogger<IdempotencyJanitor> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15), clock);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<HarborShieldDbContext>();
                var now = clock.GetUtcNow();
                var removed = await db.IdempotencyRecords.Where(r => r.ExpiresAt < now).ExecuteDeleteAsync(stoppingToken);
                if (removed > 0)
                    logger.LogInformation("Purged {Count} expired idempotency records", removed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Idempotency purge failed");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

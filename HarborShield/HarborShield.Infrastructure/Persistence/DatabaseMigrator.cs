using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace HarborShield.Infrastructure.Persistence;

public static class DatabaseMigrator
{
    public static async Task MigrateAsync(HarborShieldDbContext db, ILogger logger, CancellationToken cancellationToken = default)
    {
        var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
        if (pending.Count == 0)
            return;

        logger.LogInformation("Applying {Count} migrations: {Migrations}", pending.Count, string.Join(", ", pending));
        await db.Database.MigrateAsync(cancellationToken);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace HarborShield.Infrastructure.Persistence;

public class HarborShieldDbContextFactory : IDesignTimeDbContextFactory<HarborShieldDbContext>
{
    public HarborShieldDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("HARBORSHIELD_DB_CONNECTION")
            ?? "Host=localhost;Port=5432;Database=harborshield;Username=harborshield;Password=harborshield";

        var optionsBuilder = new DbContextOptionsBuilder<HarborShieldDbContext>();
        optionsBuilder.UseNpgsql(connectionString, npgsql =>
        {
            npgsql.UseNetTopologySuite();
            npgsql.UseVector();
        });

        return new HarborShieldDbContext(optionsBuilder.Options);
    }
}

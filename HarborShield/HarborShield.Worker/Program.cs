using HarborShield.Application;
using HarborShield.Application.RiskCases.Copilot;
using HarborShield.Infrastructure;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Persistence.Seed;
using HarborShield.RiskCopilot;
using Serilog;

namespace HarborShield.Worker;

public class Program
{
    public static async Task Main(string[] args)
    {
        var builder = Host.CreateApplicationBuilder(args);
        builder.AddServiceDefaults();

        builder.Services.AddSerilog((services, configuration) => configuration
            .ReadFrom.Configuration(builder.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate: "[{Timestamp:HH:mm:ss} {Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}"));

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddRiskCopilot(builder.Configuration);

        builder.Services.AddHostedService<PostgresNotificationListener>();
        builder.Services.AddHostedService<AnomalyDetectionWorker>();
        builder.Services.AddHostedService<SanctionsScreeningWorker>();
        builder.Services.AddHostedService<WebhookDeliveryWorker>();
        builder.Services.AddHostedService<RiskCaseEmbeddingWorker>();
        builder.Services.AddHostedService<IdempotencyJanitor>();

        var host = builder.Build();

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<HarborShieldDbContext>();
            var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();

            await DatabaseMigrator.MigrateAsync(db, logger);
            await RestrictedZoneSeeder.SeedAsync(db);

            if (builder.Configuration.GetValue("Seed:DemoData", true))
            {
                var explainer = scope.ServiceProvider.GetRequiredService<IRiskCaseExplainer>();
                await DemoDataSeeder.SeedAsync(db, explainer, logger);
                await scope.ServiceProvider.GetRequiredService<ModelWeightsProvider>().UnloadGenerationWeightsAsync();
            }
        }

        await host.RunAsync();
    }
}

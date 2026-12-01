using HarborShield.Application.Common.Interfaces;
using HarborShield.Application.Vessels.AnomalyDetection;
using HarborShield.Application.Vessels.Sanctions;
using HarborShield.Application.Vessels.TrackModel;
using HarborShield.Infrastructure.Messaging;
using HarborShield.Infrastructure.ExternalServices;
using HarborShield.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http.Resilience;
using Polly;

namespace HarborShield.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        static string GetConnectionString(IServiceProvider sp) =>
            sp.GetRequiredService<IConfiguration>().GetConnectionString("HarborShieldDb")
                ?? throw new InvalidOperationException("Connection string 'HarborShieldDb' is not configured.");

        services.AddDbContext<HarborShieldDbContext>((sp, options) =>
            options.UseNpgsql(GetConnectionString(sp), npgsql =>
            {
                npgsql.UseNetTopologySuite();
                npgsql.UseVector();
            }));

        services.AddScoped<IApplicationDbContext>(sp => sp.GetRequiredService<HarborShieldDbContext>());
        services.AddScoped<ITrackWindowSource, TrackWindowSource>();

        services.AddHealthChecks()
            .AddNpgSql(GetConnectionString, name: "postgres", tags: ["ready"]);

        services.AddHttpClient<ISanctionsScreeningClient, SanctionsScreeningClient>((sp, client) =>
            {
                var config = sp.GetRequiredService<IConfiguration>();
                var sanctionsVendorBaseUrl = config["SanctionsVendor:BaseUrl"]
                    ?? throw new InvalidOperationException("Configuration 'SanctionsVendor:BaseUrl' is not set.");

                client.BaseAddress = new Uri(sanctionsVendorBaseUrl);
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddResilienceHandler("sanctions-vendor", builder =>
            {
                builder.AddRetry(new HttpRetryStrategyOptions
                {
                    MaxRetryAttempts = 3,
                    BackoffType = DelayBackoffType.Exponential,
                    Delay = TimeSpan.FromMilliseconds(200)
                });

                builder.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 10,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(15)
                });

                builder.AddTimeout(TimeSpan.FromSeconds(5));
            });

        services.AddHttpClient(WebhookDeliveryHttpClientName.Name)
            .AddResilienceHandler("webhook-delivery", builder => builder.AddTimeout(TimeSpan.FromSeconds(10)));

        services.AddHttpClient<ITrackModelClient, TrackModelHttpClient>((sp, client) =>
            {
                var baseUrl = sp.GetRequiredService<IConfiguration>()["TrackModel:BaseUrl"];
                client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? "http://ml:8000/" : baseUrl);
                client.Timeout = Timeout.InfiniteTimeSpan;
            })
            .AddResilienceHandler("track-model", builder =>
            {
                builder.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
                {
                    FailureRatio = 0.5,
                    MinimumThroughput = 5,
                    SamplingDuration = TimeSpan.FromSeconds(30),
                    BreakDuration = TimeSpan.FromSeconds(30)
                });
                builder.AddTimeout(TimeSpan.FromSeconds(2));
            });

        services.AddHttpClient<ModelReportClient>((sp, client) =>
            {
                var baseUrl = sp.GetRequiredService<IConfiguration>()["TrackModel:BaseUrl"];
                client.BaseAddress = new Uri(string.IsNullOrWhiteSpace(baseUrl) ? "http://ml:8000/" : baseUrl);
                client.Timeout = TimeSpan.FromSeconds(5);
            });

        services.AddSingleton<WorkSignal>();

        return services;
    }
}

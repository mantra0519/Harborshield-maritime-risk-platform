using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using HarborShield.Api.Authentication;
using HarborShield.Api.ErrorHandling;
using HarborShield.Api.Idempotency;
using HarborShield.Api.Mcp;
using HarborShield.Api.Middleware;
using HarborShield.Application;
using HarborShield.Infrastructure;
using HarborShield.RiskCopilot;
using Scalar.AspNetCore;
using Serilog;

namespace HarborShield.Api;

public class Program
{
    public static void Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);
        builder.AddServiceDefaults();

        builder.Host.UseSerilog((context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
            .WriteTo.Console(outputTemplate:
                "[{Timestamp:HH:mm:ss} {Level:u3}] {CorrelationId} {SourceContext}: {Message:lj}{NewLine}{Exception}"));

        builder.Services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddRazorPages();
        builder.Services.AddOpenApi(options => options.AddDocumentTransformer<ApiKeySecuritySchemeTransformer>());

        builder.Services.AddApplication();
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddRiskCopilot(builder.Configuration);

        builder.Services.AddAuthentication(ApiKeyAuthenticationOptions.SchemeName)
            .AddScheme<ApiKeyAuthenticationOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationOptions.SchemeName, _ => { });
        builder.Services.AddAuthorization();

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy("api", context =>
            {
                var clientId = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
                var perSecond = clientId is null
                    ? 1
                    : builder.Configuration.GetValue($"RateLimits:{clientId}", builder.Configuration.GetValue("RateLimits:Default", 2));
                return RateLimitPartition.GetTokenBucketLimiter(
                    clientId ?? $"ip:{context.Connection.RemoteIpAddress}",
                    _ => new TokenBucketRateLimiterOptions
                    {
                        TokenLimit = perSecond * 60,
                        TokensPerPeriod = perSecond,
                        ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                        QueueLimit = 0
                    });
            });
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter = Math.Ceiling(retryAfter.TotalSeconds).ToString();
                return ValueTask.CompletedTask;
            };
            options.AddPolicy("dashboard", context => RateLimitPartition.GetFixedWindowLimiter(
                $"ip:{context.Connection.RemoteIpAddress}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 300, Window = TimeSpan.FromMinutes(1) }));
        });

        builder.Services.AddMcpServer(options => options.ServerInfo = new() { Name = "harborshield", Version = "1.0.0" })
            .WithHttpTransport(options => options.Stateless = true)
            .WithTools<RiskInvestigationTools>();

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        var app = builder.Build();

        app.MapDefaultEndpoints();
        app.MapOpenApi();
        app.MapScalarApiReference();

        app.UseExceptionHandler();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        app.UseMiddleware<CorrelationIdMiddleware>();

        if (!app.Environment.IsDevelopment())
            app.UseHsts();

        app.UseStaticFiles();

        app.UseAuthentication();
        app.UseRateLimiter();
        app.UseAuthorization();

        app.UseMiddleware<IdempotencyMiddleware>();

        app.MapControllers();
        app.MapMcp("/mcp").RequireAuthorization().RequireRateLimiting("api");
        app.MapRazorPages().RequireRateLimiting("dashboard");

        app.Run();
    }
}

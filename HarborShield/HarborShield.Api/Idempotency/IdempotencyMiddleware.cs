using System.Security.Claims;
using System.Security.Cryptography;
using HarborShield.Domain.Idempotency;
using HarborShield.Infrastructure.Persistence;
using HarborShield.Infrastructure.Telemetry;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HarborShield.Api.Idempotency;

public sealed class IdempotencyMiddleware(RequestDelegate next, IServiceScopeFactory scopeFactory, TimeProvider clock)
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";
    private const int MaxKeyLength = 200;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IdempotentAttribute>() is null
            || !context.Request.Headers.TryGetValue(HeaderName, out var keyValues))
        {
            await next(context);
            return;
        }

        var key = keyValues.ToString();
        if (key.Length is 0 or > MaxKeyLength)
        {
            await WriteProblem(context, StatusCodes.Status400BadRequest, $"{HeaderName} must be 1-{MaxKeyLength} characters.");
            return;
        }

        var clientId = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "anonymous";
        var method = context.Request.Method;
        var path = context.Request.Path.Value ?? "/";
        var requestHash = await HashBodyAsync(context.Request);

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HarborShieldDbContext>();

        var record = IdempotencyRecord.Begin(clientId, key, method, path, requestHash, clock.GetUtcNow());
        if (!await TryReserveAsync(db, record, context.RequestAborted))
        {
            await HandleExistingAsync(context, db, clientId, key, method, path, requestHash);
            return;
        }

        var originalBody = context.Response.Body;
        await using var buffer = new MemoryStream();
        context.Response.Body = buffer;

        try
        {
            await next(context);
        }
        catch
        {
            await ReleaseAsync(db, record);
            throw;
        }
        finally
        {
            context.Response.Body = originalBody;
        }

        buffer.Position = 0;
        var responseBody = await new StreamReader(buffer).ReadToEndAsync(context.RequestAborted);
        buffer.Position = 0;
        await buffer.CopyToAsync(originalBody, context.RequestAborted);

        if (context.Response.StatusCode is >= 200 and < 300)
        {
            record.Complete(context.Response.StatusCode, responseBody);
            await db.SaveChangesAsync(CancellationToken.None);
            Count("stored");
        }
        else
        {
            await ReleaseAsync(db, record);
        }
    }

    private static async Task<bool> TryReserveAsync(HarborShieldDbContext db, IdempotencyRecord record, CancellationToken cancellationToken)
    {
        db.IdempotencyRecords.Add(record);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(record).State = EntityState.Detached;
            return false;
        }
    }

    private async Task HandleExistingAsync(HttpContext context, HarborShieldDbContext db, string clientId, string key, string method, string path, string requestHash)
    {
        var existing = await db.IdempotencyRecords.AsNoTracking()
            .FirstAsync(r => r.ClientId == clientId && r.Key == key, context.RequestAborted);

        if (existing.ExpiresAt < clock.GetUtcNow())
        {
            await db.IdempotencyRecords.Where(r => r.Id == existing.Id).ExecuteDeleteAsync(context.RequestAborted);
            await InvokeAsync(context);
            return;
        }

        if (!existing.Matches(method, path, requestHash))
        {
            Count("mismatch");
            await WriteProblem(context, StatusCodes.Status422UnprocessableEntity, "Idempotency key was already used with a different request.");
            return;
        }

        if (existing.Status == IdempotencyStatus.InProgress)
        {
            Count("in_flight");
            context.Response.Headers.RetryAfter = "1";
            await WriteProblem(context, StatusCodes.Status409Conflict, "A request with this idempotency key is still being processed.");
            return;
        }

        Count("replayed");
        context.Response.StatusCode = existing.ResponseStatusCode!.Value;
        context.Response.ContentType = "application/json";
        context.Response.Headers[ReplayedHeader] = "true";
        await context.Response.WriteAsync(existing.ResponseBody ?? "", context.RequestAborted);
    }

    private static async Task ReleaseAsync(HarborShieldDbContext db, IdempotencyRecord record)
    {
        await db.IdempotencyRecords.Where(r => r.Id == record.Id).ExecuteDeleteAsync(CancellationToken.None);
    }

    private static async Task<string> HashBodyAsync(HttpRequest request)
    {
        request.EnableBuffering();
        var hash = await SHA256.HashDataAsync(request.Body, request.HttpContext.RequestAborted);
        request.Body.Position = 0;
        return Convert.ToHexString(hash);
    }

    private static Task WriteProblem(HttpContext context, int status, string detail)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(new { status, title = "Idempotency conflict", detail }, context.RequestAborted);
    }

    private static void Count(string outcome) =>
        HarborShieldMetrics.IdempotencyOutcomes.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}

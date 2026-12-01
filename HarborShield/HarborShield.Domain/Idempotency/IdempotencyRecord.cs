namespace HarborShield.Domain.Idempotency;

public class IdempotencyRecord
{
    public static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    public Guid Id { get; private set; }
    public string ClientId { get; private set; } = default!;
    public string Key { get; private set; } = default!;
    public string Method { get; private set; } = default!;
    public string Path { get; private set; } = default!;
    public string RequestHash { get; private set; } = default!;
    public IdempotencyStatus Status { get; private set; }
    public int? ResponseStatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset ExpiresAt { get; private set; }

    private IdempotencyRecord()
    {
    }

    public static IdempotencyRecord Begin(string clientId, string key, string method, string path, string requestHash, DateTimeOffset now)
    {
        return new IdempotencyRecord
        {
            Id = Guid.NewGuid(),
            ClientId = clientId,
            Key = key,
            Method = method,
            Path = path,
            RequestHash = requestHash,
            Status = IdempotencyStatus.InProgress,
            CreatedAt = now,
            ExpiresAt = now + Retention
        };
    }

    public void Complete(int statusCode, string body)
    {
        Status = IdempotencyStatus.Completed;
        ResponseStatusCode = statusCode;
        ResponseBody = body;
    }

    public bool Matches(string method, string path, string requestHash) =>
        Method == method && Path == path && RequestHash == requestHash;
}

public enum IdempotencyStatus
{
    InProgress,
    Completed
}

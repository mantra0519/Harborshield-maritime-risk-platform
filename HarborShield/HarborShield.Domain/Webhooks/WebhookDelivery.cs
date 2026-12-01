namespace HarborShield.Domain.Webhooks;

public class WebhookDelivery
{
    public const int MaxAttempts = 8;
    public static readonly TimeSpan BaseBackoff = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxBackoff = TimeSpan.FromHours(1);

    public Guid Id { get; private set; }
    public Guid WebhookEndpointId { get; private set; }
    public string EventType { get; private set; } = default!;
    public string PayloadJson { get; private set; } = default!;
    public WebhookDeliveryStatus Status { get; private set; }
    public int Attempts { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset NextAttemptAt { get; private set; }
    public DateTimeOffset? DeliveredAt { get; private set; }
    public DateTimeOffset? DeadLetteredAt { get; private set; }
    public string? LastError { get; private set; }

    private WebhookDelivery()
    {
    }

    public static WebhookDelivery Create(Guid webhookEndpointId, string eventType, string payloadJson, DateTimeOffset now)
    {
        return new WebhookDelivery
        {
            Id = Guid.NewGuid(),
            WebhookEndpointId = webhookEndpointId,
            EventType = eventType,
            PayloadJson = payloadJson,
            Status = WebhookDeliveryStatus.Pending,
            CreatedAt = now,
            NextAttemptAt = now
        };
    }

    public void MarkDelivered(DateTimeOffset now)
    {
        Attempts++;
        Status = WebhookDeliveryStatus.Delivered;
        DeliveredAt = now;
        LastError = null;
    }

    public void RecordFailedAttempt(string error, DateTimeOffset now, double jitter)
    {
        if (Status != WebhookDeliveryStatus.Pending)
            throw new InvalidOperationException($"Cannot record an attempt on a {Status} delivery.");

        Attempts++;
        LastError = error;

        if (Attempts >= MaxAttempts)
        {
            Status = WebhookDeliveryStatus.DeadLettered;
            DeadLetteredAt = now;
            return;
        }

        NextAttemptAt = now + ComputeBackoff(Attempts, jitter);
    }

    public void DeadLetter(string reason, DateTimeOffset now)
    {
        Status = WebhookDeliveryStatus.DeadLettered;
        LastError = reason;
        DeadLetteredAt = now;
    }

    public void Replay(DateTimeOffset now)
    {
        if (Status != WebhookDeliveryStatus.DeadLettered)
            throw new InvalidOperationException("Only dead-lettered deliveries can be replayed.");

        Status = WebhookDeliveryStatus.Pending;
        Attempts = 0;
        DeadLetteredAt = null;
        NextAttemptAt = now;
    }

    public static TimeSpan ComputeBackoff(int attempt, double jitter)
    {
        if (jitter is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(jitter));

        var exponential = BaseBackoff.TotalSeconds * Math.Pow(2, attempt - 1);
        var capped = Math.Min(exponential, MaxBackoff.TotalSeconds);
        return TimeSpan.FromSeconds(capped * (0.5 + jitter / 2));
    }
}

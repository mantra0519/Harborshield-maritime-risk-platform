using FluentAssertions;
using HarborShield.Domain.Webhooks;

namespace HarborShield.UnitTests.Domain.Webhooks;

public class WebhookDeliveryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1, 0.0, 7.5)]
    [InlineData(1, 1.0, 15)]
    [InlineData(3, 1.0, 60)]
    [InlineData(20, 1.0, 3600)]
    public void ComputeBackoff_IsExponentialJitteredAndCapped(int attempt, double jitter, double expectedSeconds)
    {
        WebhookDelivery.ComputeBackoff(attempt, jitter).TotalSeconds.Should().BeApproximately(expectedSeconds, 0.001);
    }

    [Fact]
    public void RecordFailedAttempt_SchedulesNextAttemptInTheFuture()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "risk_case.created", "{}", T0);

        delivery.RecordFailedAttempt("HTTP 503", T0, jitter: 1.0);

        delivery.Status.Should().Be(WebhookDeliveryStatus.Pending);
        delivery.Attempts.Should().Be(1);
        delivery.NextAttemptAt.Should().Be(T0 + TimeSpan.FromSeconds(15));
    }

    [Fact]
    public void RecordFailedAttempt_DeadLettersAfterMaxAttempts()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "risk_case.created", "{}", T0);

        for (var i = 0; i < WebhookDelivery.MaxAttempts; i++)
            delivery.RecordFailedAttempt("timeout", T0, 0.5);

        delivery.Status.Should().Be(WebhookDeliveryStatus.DeadLettered);
        delivery.DeadLetteredAt.Should().Be(T0);
        var act = () => delivery.RecordFailedAttempt("again", T0, 0.5);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Replay_ResetsDeadLetteredDelivery()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "risk_case.created", "{}", T0);
        delivery.DeadLetter("endpoint removed", T0);

        delivery.Replay(T0.AddHours(1));

        delivery.Status.Should().Be(WebhookDeliveryStatus.Pending);
        delivery.Attempts.Should().Be(0);
        delivery.NextAttemptAt.Should().Be(T0.AddHours(1));
    }

    [Fact]
    public void Replay_RejectsDeliveriesThatAreNotDeadLettered()
    {
        var delivery = WebhookDelivery.Create(Guid.NewGuid(), "risk_case.created", "{}", T0);

        var act = () => delivery.Replay(T0);

        act.Should().Throw<InvalidOperationException>();
    }
}

using FluentAssertions;
using HarborShield.Domain.Idempotency;

namespace HarborShield.UnitTests.Domain.Idempotency;

public class IdempotencyRecordTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Begin_StartsInProgressWithRetentionWindow()
    {
        var record = IdempotencyRecord.Begin("client-a", "key-1", "POST", "/api/vessels", "ABC", T0);

        record.Status.Should().Be(IdempotencyStatus.InProgress);
        record.ExpiresAt.Should().Be(T0 + IdempotencyRecord.Retention);
        record.ResponseBody.Should().BeNull();
    }

    [Theory]
    [InlineData("POST", "/api/vessels", "ABC", true)]
    [InlineData("POST", "/api/vessels", "XYZ", false)]
    [InlineData("POST", "/api/other", "ABC", false)]
    [InlineData("PUT", "/api/vessels", "ABC", false)]
    public void Matches_RequiresSameMethodPathAndBody(string method, string path, string hash, bool expected)
    {
        var record = IdempotencyRecord.Begin("client-a", "key-1", "POST", "/api/vessels", "ABC", T0);

        record.Matches(method, path, hash).Should().Be(expected);
    }

    [Fact]
    public void Complete_StoresResponse()
    {
        var record = IdempotencyRecord.Begin("client-a", "key-1", "POST", "/api/vessels", "ABC", T0);

        record.Complete(201, "{\"id\":1}");

        record.Status.Should().Be(IdempotencyStatus.Completed);
        record.ResponseStatusCode.Should().Be(201);
    }
}

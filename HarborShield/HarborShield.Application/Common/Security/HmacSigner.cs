using System.Security.Cryptography;
using System.Text;

namespace HarborShield.Application.Common.Security;

public static class HmacSigner
{
    public static string ComputeSignature(string secret, string payload)
    {
        var keyBytes = Encoding.UTF8.GetBytes(secret);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);

        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(payloadBytes);

        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static bool Verify(string secret, string payload, string signature)
    {
        var expected = ComputeSignature(secret, payload);

        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(signature));
    }

    public static bool VerifyTimestamped(string secret, string payload, string timestamp, string signature, DateTimeOffset now, TimeSpan tolerance)
    {
        if (!long.TryParse(timestamp, out var unixSeconds))
            return false;

        var age = now - DateTimeOffset.FromUnixTimeSeconds(unixSeconds);
        if (age.Duration() > tolerance)
            return false;

        return Verify(secret, $"{timestamp}.{payload}", signature);
    }
}

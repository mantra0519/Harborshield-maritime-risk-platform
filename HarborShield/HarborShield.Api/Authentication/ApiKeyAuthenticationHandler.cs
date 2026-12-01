using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace HarborShield.Api.Authentication;

public class ApiKeyAuthenticationHandler(
    IOptionsMonitor<ApiKeyAuthenticationOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration) : AuthenticationHandler<ApiKeyAuthenticationOptions>(options, logger, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(ApiKeyAuthenticationOptions.HeaderName, out var provided) || string.IsNullOrEmpty(provided))
            return Task.FromResult(AuthenticateResult.NoResult());

        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided.ToString()));

        foreach (var (clientId, key) in ConfiguredClients())
        {
            var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
            if (!CryptographicOperations.FixedTimeEquals(providedHash, expectedHash))
                continue;

            var identity = new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, clientId), new Claim(ClaimTypes.Name, clientId)],
                Scheme.Name);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
        }

        return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
    }

    private IEnumerable<(string ClientId, string Key)> ConfiguredClients()
    {
        foreach (var client in configuration.GetSection("Auth:Clients").GetChildren())
        {
            if (!string.IsNullOrWhiteSpace(client.Value))
                yield return (client.Key, client.Value);
        }

        var legacy = configuration["Auth:ApiKey"];
        if (!string.IsNullOrWhiteSpace(legacy))
            yield return ("default", legacy);
    }
}

using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CoffeeShop.Security.StaffTokens;

/// <summary>What a staff token says: who switched in, with which role, in which store, on which device.</summary>
public sealed record StaffTokenClaims(Guid StaffId, string Role, Guid StoreId, Guid DeviceId, DateTimeOffset ExpiresAt);

/// <summary>A signed staff token and its expiry.</summary>
public sealed record IssuedStaffToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Issues and validates staff session tokens (JWT, RS256, <c>iss=coffeeshop-staff</c>, at most 12 h).</summary>
public interface IStaffTokenService
{
    /// <summary>Signs a token for a staff member who has just entered the right PIN on <paramref name="deviceId"/>.</summary>
    Task<IssuedStaffToken> IssueAsync(Guid staffId, string role, Guid storeId, Guid deviceId, CancellationToken cancellationToken);

    /// <summary>The token's claims, or <see langword="null"/> when the signature, issuer, audience, lifetime or claims are wrong.</summary>
    Task<StaffTokenClaims?> ValidateAsync(string token, CancellationToken cancellationToken);

    /// <summary>The JSON Web Key Set that verifies staff tokens (<c>/api/catalog/.well-known/staff-jwks.json</c>).</summary>
    Task<object> GetJwksAsync(CancellationToken cancellationToken);
}

internal sealed class StaffTokenService(IStaffTokenSigner signer, IOptions<SecurityOptions> options, TimeProvider clock) : IStaffTokenService
{
    private static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(12);
    private static readonly TimeSpan ClockSkew = TimeSpan.FromSeconds(30);
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };

    private StaffTokenOptions Options => options.Value.StaffToken;

    public async Task<IssuedStaffToken> IssueAsync(Guid staffId, string role, Guid storeId, Guid deviceId, CancellationToken cancellationToken)
    {
        if (!CoffeeShopRoles.IsStaffRole(role))
        {
            throw new ArgumentException($"'{role}' is not a staff role.", nameof(role));
        }

        var now = clock.GetUtcNow();
        var lifetime = Options.Lifetime > TimeSpan.Zero && Options.Lifetime < MaxLifetime ? Options.Lifetime : MaxLifetime;
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds((now + lifetime).ToUnixTimeSeconds());

        var payload = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
        {
            ["iss"] = Options.Issuer,
            ["aud"] = Options.Audience,
            ["sub"] = staffId.ToString(),
            ["role"] = role,
            ["store_id"] = storeId.ToString(),
            ["device_id"] = deviceId.ToString(),
            ["jti"] = Guid.CreateVersion7().ToString(),
            ["iat"] = now.ToUnixTimeSeconds(),
            ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = expiresAt.ToUnixTimeSeconds(),
        });

        // kid is part of the signed header, so ask for the current key id first.
        var keyId = await signer.GetCurrentKeyIdAsync(cancellationToken);
        var header = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, string> { ["alg"] = "RS256", ["typ"] = "JWT", ["kid"] = keyId });
        var signingInput = $"{Base64Url.EncodeToString(header)}.{Base64Url.EncodeToString(payload)}";
        var (signedWith, signature) = await signer.SignAsync(Encoding.ASCII.GetBytes(signingInput), cancellationToken);
        if (signedWith != keyId)
        {
            throw new InvalidOperationException("The staff token signing key rotated while signing; retry.");
        }

        return new IssuedStaffToken($"{signingInput}.{Base64Url.EncodeToString(signature)}", expiresAt);
    }

    public async Task<StaffTokenClaims?> ValidateAsync(string token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            return null;
        }

        var keys = await signer.GetPublicKeysAsync(cancellationToken);
        var result = await _handler.ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = Options.Issuer,
            ValidAudience = Options.Audience,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKeys = keys.Select(k => new RsaSecurityKey(k.Parameters) { KeyId = k.KeyId }),
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                return expires is { } exp && exp > now - ClockSkew && (notBefore is null || notBefore <= now + ClockSkew);
            },
        });

        if (!result.IsValid
            || !Guid.TryParse(Text(result.Claims, "sub"), out var staffId)
            || Text(result.Claims, "role") is not { } role || !CoffeeShopRoles.IsStaffRole(role)
            || !Guid.TryParse(Text(result.Claims, "store_id"), out var storeId)
            || !Guid.TryParse(Text(result.Claims, "device_id"), out var deviceId))
        {
            return null;
        }

        return new StaffTokenClaims(staffId, role, storeId, deviceId, new DateTimeOffset(((JsonWebToken)result.SecurityToken).ValidTo, TimeSpan.Zero));
    }

    private static string? Text(IDictionary<string, object> claims, string name) =>
        claims.TryGetValue(name, out var value) ? value as string : null;

    public async Task<object> GetJwksAsync(CancellationToken cancellationToken)
    {
        var keys = await signer.GetPublicKeysAsync(cancellationToken);
        return new
        {
            keys = keys.Select(k => new
            {
                kty = "RSA",
                use = "sig",
                alg = "RS256",
                kid = k.KeyId,
                n = Base64Url.EncodeToString(k.Parameters.Modulus),
                e = Base64Url.EncodeToString(k.Parameters.Exponent),
            }).ToArray(),
        };
    }
}

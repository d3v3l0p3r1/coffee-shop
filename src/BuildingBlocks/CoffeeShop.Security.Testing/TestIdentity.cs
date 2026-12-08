using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using CoffeeShop.Security.StaffTokens;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CoffeeShop.Security.Testing;

/// <summary>
/// A fake Entra ID issuer for tests: <see cref="UseFakeEntra"/> makes the host accept tokens from
/// <see cref="CreateEntraToken"/> instead of real Entra tokens. Everything else (staff tokens, policies) is the real code.
/// </summary>
public static class TestIdentity
{
    public const string Issuer = "https://login.test/coffeeshop/v2.0";
    public const string Audience = "api://coffeeshop-api";

    private static readonly RsaSecurityKey Key = new(RSA.Create(2048)) { KeyId = "test-entra" };

    /// <summary>Replaces the Entra metadata with the test key and issuer.</summary>
    public static IServiceCollection UseFakeEntra(this IServiceCollection services) =>
        services.PostConfigure<JwtBearerOptions>(CoffeeShopAuthentication.EntraScheme, options =>
        {
            options.Authority = null;
            options.MetadataAddress = null!;
            options.Configuration = new Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectConfiguration { Issuer = Issuer };
            options.TokenValidationParameters.ValidIssuer = Issuer;
            options.TokenValidationParameters.ValidAudience = Audience;
            options.TokenValidationParameters.IssuerSigningKey = Key;
        });

    /// <summary>An access token as Entra would issue it for <c>coffeeshop-api</c>.</summary>
    public static string CreateEntraToken(Guid objectId, IEnumerable<string> roles, Guid? storeId = null, TimeSpan? lifetime = null)
    {
        var claims = new List<Claim> { new("oid", objectId.ToString()), new("sub", objectId.ToString()) };
        claims.AddRange(roles.Select(r => new Claim("roles", r)));
        if (storeId is { } store)
        {
            claims.Add(new Claim("store_id", store.ToString()));
        }

        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            NotBefore = now.AddMinutes(-1),
            IssuedAt = now.AddMinutes(-1),
            Expires = now + (lifetime ?? TimeSpan.FromHours(1)),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.RsaSha256),
        });
    }
}

/// <summary>A caller in a test: an Entra account plus, on a device, optional staff and override tokens.</summary>
public sealed record TestCaller(string Name, Guid ObjectId, string[] Roles, Guid? StoreId)
{
    public string? StaffToken { get; init; }

    public string? OverrideToken { get; init; }

    /// <summary>The roles the API sees after the staff token is applied.</summary>
    public IReadOnlyCollection<string> EffectiveRoles { get; init; } = Roles;

    public static TestCaller Device(Guid storeId, string role = CoffeeShopRoles.PosDevice) =>
        new($"{role} device", Guid.CreateVersion7(), [role], storeId);

    public static TestCaller User(string role, Guid? storeId) =>
        new(role, Guid.CreateVersion7(), [role], storeId);

    /// <summary>This device with a staff member switched in (token signed by the host's own staff token service).</summary>
    public async Task<TestCaller> WithStaffAsync(IStaffTokenService tokens, Guid staffId, string role, CancellationToken ct = default) =>
        this with
        {
            Name = $"{role} on {Name}",
            StaffToken = (await tokens.IssueAsync(staffId, role, StoreId!.Value, ObjectId, ct)).Token,
            EffectiveRoles = [role, .. Roles],
        };

    /// <summary>Adds Authorization and the staff/override headers.</summary>
    public HttpRequestMessage Authorize(HttpRequestMessage request)
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", TestIdentity.CreateEntraToken(ObjectId, Roles, StoreId));
        if (StaffToken is not null)
        {
            request.Headers.Add(CoffeeShopHeaders.StaffToken, StaffToken);
        }

        if (OverrideToken is not null)
        {
            request.Headers.Add(CoffeeShopHeaders.OverrideToken, OverrideToken);
        }

        return request;
    }

    public override string ToString() => Name;
}

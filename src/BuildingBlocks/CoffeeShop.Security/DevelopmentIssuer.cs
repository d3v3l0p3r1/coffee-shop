using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace CoffeeShop.Security;

/// <summary>
/// Local stand-in for Entra ID (<c>Security:DevelopmentIssuer:Enabled=true</c>, Development only): <c>POST /dev/token</c>
/// returns an access token with the roles and store you ask for, accepted like an Entra token. For the Aspire app, the
/// end-to-end tests and PWA development before the tenant exists (T15). The host refuses to start with it outside
/// Development.
/// </summary>
public static class DevelopmentIssuer
{
    public const string ConfigurationKey = "Security:DevelopmentIssuer:Enabled";
    public const string Issuer = "coffeeshop-development";
    public const string TokenPath = "/dev/token";

    /// <summary>Body of <c>POST /dev/token</c>. A new object id is made up when <see cref="ObjectId"/> is empty.</summary>
    public sealed record TokenRequest(string[]? Roles, Guid? StoreId, Guid? ObjectId);

    /// <summary>Answer of <c>POST /dev/token</c>.</summary>
    public sealed record TokenResponse(string AccessToken, Guid ObjectId, DateTimeOffset ExpiresAt);

    internal static IHostApplicationBuilder AddDevelopmentIssuer(this IHostApplicationBuilder builder)
    {
        if (!builder.Configuration.GetValue<bool>(ConfigurationKey))
        {
            return builder;
        }

        if (!builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException($"{ConfigurationKey} is for local development only; turn it off in {builder.Environment.EnvironmentName}.");
        }

        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "development" };
        builder.Services.AddSingleton(new DevelopmentKey(key));
        builder.Services.PostConfigure<JwtBearerOptions>(CoffeeShopAuthentication.EntraScheme, options =>
        {
            var parameters = options.TokenValidationParameters;
            parameters.ValidIssuers = [.. parameters.ValidIssuers ?? [], .. parameters.ValidIssuer is { } issuer ? [issuer] : Array.Empty<string>(), Issuer];
            parameters.IssuerSigningKeys = [.. parameters.IssuerSigningKeys ?? [], .. parameters.IssuerSigningKey is { } signing ? [signing] : Array.Empty<SecurityKey>(), key];
        });
        return builder;
    }

    /// <summary>Maps <c>POST /dev/token</c> when the development issuer is on; otherwise does nothing.</summary>
    public static IEndpointRouteBuilder MapDevelopmentIssuer(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        if (endpoints.ServiceProvider.GetService<DevelopmentKey>() is not { } key)
        {
            return endpoints;
        }

        var audience = endpoints.ServiceProvider.GetRequiredService<IConfiguration>()
            .GetSection("Security:Entra:Audiences").Get<string[]>()?.FirstOrDefault() ?? "api://coffeeshop-api";
        endpoints.MapPost(TokenPath, (TokenRequest request, TimeProvider clock) =>
        {
            var objectId = request.ObjectId ?? Guid.CreateVersion7();
            var claims = new List<Claim> { new(CoffeeShopClaims.ObjectId, objectId.ToString()), new("sub", objectId.ToString()) };
            claims.AddRange((request.Roles ?? []).Select(r => new Claim(CoffeeShopClaims.Role, r)));
            if (request.StoreId is { } store)
            {
                claims.Add(new Claim(CoffeeShopClaims.StoreId, store.ToString()));
            }

            var now = clock.GetUtcNow();
            var expires = now.AddHours(8);
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = audience,
                Subject = new ClaimsIdentity(claims),
                IssuedAt = now.UtcDateTime,
                NotBefore = now.UtcDateTime,
                Expires = expires.UtcDateTime,
                SigningCredentials = new SigningCredentials(key.Key, SecurityAlgorithms.RsaSha256),
            });
            return TypedResults.Ok(new TokenResponse(token, objectId, expires));
        }).AllowAnonymous().ExcludeFromDescription();
        return endpoints;
    }

    internal sealed record DevelopmentKey(RsaSecurityKey Key);
}

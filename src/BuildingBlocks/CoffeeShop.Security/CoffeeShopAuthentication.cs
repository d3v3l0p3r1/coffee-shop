using Azure.Identity;
using Azure.Security.KeyVault.Keys;
using CoffeeShop.Persistence;
using CoffeeShop.Security.StaffTokens;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Security;

/// <summary>Registration of authentication, authorization and staff tokens (T14).</summary>
public static class CoffeeShopAuthentication
{
    /// <summary>The default scheme: Entra token plus staff and override tokens.</summary>
    public const string Scheme = "CoffeeShop";

    /// <summary>JWT bearer scheme that validates Entra ID access tokens for <c>coffeeshop-api</c>.</summary>
    public const string EntraScheme = "Entra";

    /// <summary>JWT bearer scheme that validates customer access tokens from the customer tenant (External ID, T36).</summary>
    public const string CustomerScheme = "Customers";

    /// <summary>
    /// SignalR hubs (<c>/hubs/*</c>): browsers cannot set headers on a WebSocket, so the tokens may come as query
    /// parameters <c>access_token</c>, <c>staff_token</c> and <c>override_token</c> there, and only there.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string> HubQueryNames = new Dictionary<string, string>
    {
        [CoffeeShopHeaders.StaffToken] = "staff_token",
        [CoffeeShopHeaders.OverrideToken] = "override_token",
    };

    internal static bool IsHubRequest(HttpRequest request) => request.Path.StartsWithSegments("/hubs");

    /// <summary>
    /// Entra JWT bearer, the CoffeeShop scheme (default), the role policies of <see cref="CoffeeShopPolicies"/>,
    /// <see cref="ICurrentUser"/> and the staff token services. Call <c>UseAuthentication</c> and <c>UseAuthorization</c>
    /// in the pipeline. The default policy requires an authenticated user; endpoints opt into roles.
    /// </summary>
    public static IHostApplicationBuilder AddCoffeeShopAuthentication(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddStaffTokens();
        builder.Services.AddHttpContextAccessor();
        builder.Services.TryAddScoped<ICurrentUser, HttpCurrentUser>();

        var security = builder.Configuration.GetSection(SecurityOptions.SectionName).Get<SecurityOptions>() ?? new SecurityOptions();
        var entra = security.Entra;
        var customers = security.Customers;
        builder.Services
            .AddAuthentication(Scheme)
            .AddJwtBearer(EntraScheme, options =>
            {
                options.MapInboundClaims = false;
                if (entra.TenantId.Length > 0)
                {
                    options.Authority = entra.Authority;
                }

                options.TokenValidationParameters.ValidAudiences = entra.Audiences;
                options.TokenValidationParameters.NameClaimType = CoffeeShopClaims.ObjectId;
                options.TokenValidationParameters.RoleClaimType = CoffeeShopClaims.Role;
                options.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        if (IsHubRequest(context.Request) && context.Request.Query["access_token"].ToString() is { Length: > 0 } token)
                        {
                            context.Token = token;
                        }

                        return Task.CompletedTask;
                    },
                };
            })
            .AddJwtBearer(CustomerScheme, options =>
            {
                options.MapInboundClaims = false;
                if (customers.Authority.Length > 0)
                {
                    options.Authority = customers.Authority;
                }

                options.TokenValidationParameters.ValidAudiences = customers.Audiences;
                options.TokenValidationParameters.NameClaimType = CoffeeShopClaims.ObjectId;
            })
            .AddScheme<AuthenticationSchemeOptions, CoffeeShopAuthenticationHandler>(Scheme, configureOptions: null);

        builder.Services.AddAuthorization(CoffeeShopPolicies.Configure);
        builder.AddDevelopmentIssuer();
        return builder;
    }

    /// <summary>
    /// Staff token issuing and validation only (<see cref="IStaffTokenService"/>). Called by <see cref="AddCoffeeShopAuthentication"/>
    /// and by the module that issues tokens (Catalog), so it works in the monolith and after an extraction.
    /// </summary>
    public static IHostApplicationBuilder AddStaffTokens(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddOptions<SecurityOptions>().BindConfiguration(SecurityOptions.SectionName);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<IStaffTokenService, StaffTokenService>();

        var environment = builder.Environment;
        var configuration = builder.Configuration;
        builder.Services.TryAddSingleton<IStaffTokenSigner>(sp =>
        {
            var options = sp.GetRequiredService<IOptions<SecurityOptions>>().Value.StaffToken;
            var vault = options.KeyVaultUri is { Length: > 0 } uri ? uri : configuration["KeyVault:Uri"];
            if (string.IsNullOrWhiteSpace(vault))
            {
                return environment.IsProduction()
                    ? throw new InvalidOperationException(
                        "Staff tokens need a Key Vault key in Production: set KeyVault__Uri (or Security__StaffToken__KeyVaultUri).")
                    : new LocalStaffTokenSigner();
            }

            var credential = new DefaultAzureCredential();
            return new KeyVaultStaffTokenSigner(new KeyClient(new Uri(vault), credential), credential, options.KeyName, sp.GetRequiredService<TimeProvider>());
        });
        return builder;
    }

    /// <summary>
    /// <c>UseAuthentication</c>, then copies the caller's store and actor into the scope's <see cref="ScopeContext"/>
    /// (store query filter, <c>updated_by</c>, audit log), then <c>UseAuthorization</c>.
    /// </summary>
    public static IApplicationBuilder UseCoffeeShopAuthentication(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.UseAuthentication();
        app.Use(async (context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated == true && context.RequestServices.GetService<ScopeContext>() is { } scope)
            {
                var user = new ClaimsCurrentUser(context.User);
                scope.StoreId = user.StoreId;
                scope.UserId = ((ICurrentUser)user).ActorId;
                scope.Role = user.Roles.FirstOrDefault(r => !CoffeeShopRoles.Devices.Contains(r)) ?? user.Roles.FirstOrDefault();
                scope.ApprovedBy = user.OverrideStaffId?.ToString();
            }

            await next(context);
        });
        app.UseAuthorization();
        return app;
    }

    /// <summary>Maps the anonymous staff JWKS (public keys that verify staff tokens) at <paramref name="pattern"/>.</summary>
    public static RouteHandlerBuilder MapStaffTokenJwks(this IEndpointRouteBuilder endpoints, string pattern)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        return endpoints.MapGet(pattern, async (IStaffTokenService tokens, HttpContext context) =>
            {
                context.Response.Headers.CacheControl = "public, max-age=300";
                return Results.Json(await tokens.GetJwksAsync(context.RequestAborted));
            })
            .AllowAnonymous()
            .ExcludeFromDescription();
    }
}

using System.Security.Claims;
using System.Text.Encodings.Web;
using CoffeeShop.Security.StaffTokens;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Security;

/// <summary>
/// The default scheme. Validates the Entra access token (scheme <see cref="CoffeeShopAuthentication.EntraScheme"/>),
/// then builds the effective principal (T14):
/// <list type="bullet">
/// <item>store: the token's store claim; an Owner or Admin without one may choose a store with <c>X-Store-Id</c>;</item>
/// <item>on a device account, a valid <c>X-Staff-Token</c> for the same store and device adds the staff member: roles
/// become the staff role plus the device role. A missing, expired or foreign staff token leaves device-only rights;</item>
/// <item>a valid <c>X-Override-Token</c> of a Manager or Owner for the same store and device adds the approving manager.</item>
/// </list>
/// Tokens and PINs are never logged.
/// </summary>
internal sealed class CoffeeShopAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IStaffTokenService staffTokens,
    IOptions<SecurityOptions> security)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    private static readonly string[] OwnerRoles = [CoffeeShopRoles.Owner, CoffeeShopRoles.Admin];
    private static readonly string[] OverrideRoles = [CoffeeShopRoles.Manager, CoffeeShopRoles.Owner];

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var entra = await Context.AuthenticateAsync(CoffeeShopAuthentication.EntraScheme);
        if (!entra.Succeeded)
        {
            if (entra.None)
            {
                return AuthenticateResult.NoResult();
            }

            // Not a staff-tenant token: perhaps a customer's (T36).
            var customer = await Context.AuthenticateAsync(CoffeeShopAuthentication.CustomerScheme);
            return customer.Succeeded ? Customer(customer.Principal) : AuthenticateResult.Fail(entra.Failure!);
        }

        var source = entra.Principal;
        if (!Guid.TryParse(source.FindFirst(CoffeeShopClaims.ObjectId)?.Value, out var objectId))
        {
            return AuthenticateResult.Fail("The access token has no object id (oid).");
        }

        var entraRoles = source.FindAll(CoffeeShopClaims.Role).Select(c => c.Value).Distinct().ToList();
        if (entraRoles.Contains(CoffeeShopRoles.Customer))
        {
            return Customer(source); // the development issuer's customer tokens; never staff rights as well
        }

        var storeId = StoreFrom(source, entraRoles);
        var roles = entraRoles;
        var claims = new List<Claim> { new(CoffeeShopClaims.ObjectId, objectId.ToString()) };
        if (storeId is { } store)
        {
            claims.Add(new Claim(CoffeeShopClaims.StoreId, store.ToString()));
        }

        var isDevice = entraRoles.Any(CoffeeShopRoles.Devices.Contains);
        if (isDevice && storeId is { } deviceStore)
        {
            if (await StaffFromHeaderAsync(CoffeeShopHeaders.StaffToken, deviceStore, objectId) is { } staff)
            {
                claims.Add(new Claim(CoffeeShopClaims.StaffId, staff.StaffId.ToString()));
                claims.Add(new Claim(CoffeeShopClaims.DeviceId, objectId.ToString()));
                roles = [staff.Role, .. entraRoles.Where(CoffeeShopRoles.Devices.Contains)];
            }

            if (await StaffFromHeaderAsync(CoffeeShopHeaders.OverrideToken, deviceStore, objectId) is { } manager
                && OverrideRoles.Contains(manager.Role))
            {
                claims.Add(new Claim(CoffeeShopClaims.OverrideStaffId, manager.StaffId.ToString()));
                claims.Add(new Claim(CoffeeShopClaims.OverrideRole, manager.Role));
            }
        }

        claims.AddRange(roles.Select(r => new Claim(CoffeeShopClaims.Role, r)));
        var identity = new ClaimsIdentity(claims, Scheme.Name, CoffeeShopClaims.ObjectId, CoffeeShopClaims.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    /// <summary>A customer: object id and the role <c>Customer</c>, nothing else from the token (no store, no other role).</summary>
    private AuthenticateResult Customer(ClaimsPrincipal source)
    {
        if (!Guid.TryParse(source.FindFirst(CoffeeShopClaims.ObjectId)?.Value, out var objectId))
        {
            return AuthenticateResult.Fail("The access token has no object id (oid).");
        }

        Claim[] claims = [new(CoffeeShopClaims.ObjectId, objectId.ToString()), new(CoffeeShopClaims.Role, CoffeeShopRoles.Customer)];
        var identity = new ClaimsIdentity(claims, Scheme.Name, CoffeeShopClaims.ObjectId, CoffeeShopClaims.Role);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        Context.ChallengeAsync(CoffeeShopAuthentication.EntraScheme, properties);

    private Guid? StoreFrom(ClaimsPrincipal source, List<string> roles)
    {
        var claim = source.FindFirst(security.Value.Entra.StoreIdClaim) ?? source.FindFirst(CoffeeShopClaims.StoreId);
        if (Guid.TryParse(claim?.Value, out var store))
        {
            return store;
        }

        // Owners and Admins have no store attribute; they pick a store per request. Checking it against their allowed
        // stores needs the stores list (T17); until then every store is allowed for them.
        return roles.Any(OwnerRoles.Contains) && Guid.TryParse(Request.Headers[CoffeeShopHeaders.StoreId], out var chosen)
            ? chosen
            : null;
    }

    private async Task<StaffTokenClaims?> StaffFromHeaderAsync(string header, Guid storeId, Guid deviceId)
    {
        var value = Request.Headers[header].ToString();
        if (value.Length == 0 && CoffeeShopAuthentication.IsHubRequest(Request)
            && CoffeeShopAuthentication.HubQueryNames.TryGetValue(header, out var queryName))
        {
            value = Request.Query[queryName].ToString();
        }

        if (value.Length == 0)
        {
            return null;
        }

        var staff = await staffTokens.ValidateAsync(value, Context.RequestAborted);
        if (staff is null || staff.StoreId != storeId || staff.DeviceId != deviceId)
        {
            Logger.LogInformation("Ignored the {Header} header: invalid, expired, or for another store or device.", header);
            return null;
        }

        return staff;
    }
}

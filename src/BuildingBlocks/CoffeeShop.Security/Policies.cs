using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace CoffeeShop.Security;

/// <summary>
/// Authorization policies (T14). Endpoints opt in with <c>RequireAuthorization(CoffeeShopPolicies.Manager)</c>; higher
/// roles pass lower policies where the business allows it (a Manager can do a Cashier's work, not a Barista device's).
/// </summary>
public static class CoffeeShopPolicies
{
    /// <summary>Cashier, Manager, Owner.</summary>
    public const string Cashier = nameof(Cashier);

    /// <summary>Barista, Manager, Owner.</summary>
    public const string Barista = nameof(Barista);

    /// <summary>Cashier, Barista, Manager, Owner: any staff member at work (reading an order).</summary>
    public const string Staff = nameof(Staff);

    /// <summary>Barista, Manager, Owner, KdsDevice: the barista display and its tickets (T19).</summary>
    public const string Kitchen = nameof(Kitchen);

    /// <summary>Manager, Owner, Admin.</summary>
    public const string Manager = nameof(Manager);

    /// <summary>Owner, Admin.</summary>
    public const string Owner = nameof(Owner);

    /// <summary>PosDevice, KdsDevice.</summary>
    public const string Device = nameof(Device);

    /// <summary>A signed-in customer (T36).</summary>
    public const string Customer = nameof(Customer);

    /// <summary>A customer for themselves, or a Cashier (Manager, Owner) at the counter for a customer they looked up (T36).</summary>
    public const string CustomerOrCashier = nameof(CustomerOrCashier);

    /// <summary>PosDevice, KdsDevice, Manager, Owner, Admin: read models both the shop devices and managers need (the menu).</summary>
    public const string DeviceOrManager = nameof(DeviceOrManager);

    /// <summary>
    /// A Manager (or higher) is signed in, or the request carries a valid manager override token
    /// (<see cref="CoffeeShopHeaders.OverrideToken"/>). Use <see cref="RequireManagerOverride{TBuilder}"/>.
    /// </summary>
    public const string ManagerOverride = nameof(ManagerOverride);

    /// <summary>Roles each role-based policy accepts.</summary>
    public static IReadOnlyDictionary<string, string[]> Roles { get; } = new Dictionary<string, string[]>
    {
        [Cashier] = [CoffeeShopRoles.Cashier, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner],
        [Barista] = [CoffeeShopRoles.Barista, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner],
        [Staff] = [CoffeeShopRoles.Cashier, CoffeeShopRoles.Barista, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner],
        [Kitchen] = [CoffeeShopRoles.Barista, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner, CoffeeShopRoles.KdsDevice],
        [Manager] = [CoffeeShopRoles.Manager, CoffeeShopRoles.Owner, CoffeeShopRoles.Admin],
        [Owner] = [CoffeeShopRoles.Owner, CoffeeShopRoles.Admin],
        [Device] = [CoffeeShopRoles.PosDevice, CoffeeShopRoles.KdsDevice],
        [Customer] = [CoffeeShopRoles.Customer],
        [CustomerOrCashier] = [CoffeeShopRoles.Customer, CoffeeShopRoles.Cashier, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner],
        [DeviceOrManager] = [CoffeeShopRoles.PosDevice, CoffeeShopRoles.KdsDevice, CoffeeShopRoles.Manager, CoffeeShopRoles.Owner, CoffeeShopRoles.Admin],
    };

    /// <summary>
    /// Requires a Manager, or a Cashier/Barista whose request carries a manager override token (refunds, voids). The
    /// audit log then records the cashier as actor and the manager as approver.
    /// </summary>
    public static TBuilder RequireManagerOverride<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.RequireAuthorization(ManagerOverride);

    internal static void Configure(AuthorizationOptions options)
    {
        // Default deny (T15): an endpoint without [Authorize] metadata still needs a signed-in caller. Anonymous
        // endpoints say so with AllowAnonymous (health, deployment ping, JWKS, PSP webhooks).
        options.FallbackPolicy = new AuthorizationPolicyBuilder(CoffeeShopAuthentication.Scheme).RequireAuthenticatedUser().Build();

        foreach (var (name, roles) in Roles)
        {
            options.AddPolicy(name, policy => policy.RequireAuthenticatedUser().RequireClaim(CoffeeShopClaims.Role, roles));
        }

        options.AddPolicy(ManagerOverride, policy => policy.RequireAuthenticatedUser().RequireAssertion(context =>
            Roles[Manager].Any(r => context.User.HasClaim(CoffeeShopClaims.Role, r))
            || context.User.HasClaim(c => c.Type == CoffeeShopClaims.OverrideStaffId)));
    }
}

/// <summary>Endpoint metadata helpers.</summary>
public static class CoffeeShopEndpointExtensions
{
    /// <summary>The policies an endpoint requires (for the policy matrix test and docs).</summary>
    public static IEnumerable<string> RequiredPolicies(this Endpoint endpoint)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>();
    }
}

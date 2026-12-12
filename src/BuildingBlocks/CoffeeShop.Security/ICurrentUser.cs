using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace CoffeeShop.Security;

/// <summary>
/// Who is calling (T14). Built from the effective principal: the Entra token (user or device account) plus, on a
/// shared POS/KDS device, the staff token of the person who switched in with their PIN.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Entra object id of the signed-in account (for a device, the device account).</summary>
    Guid? UserObjectId { get; }

    /// <summary>Staff member signed in on the device with a valid staff token.</summary>
    Guid? StaffId { get; }

    /// <summary>The device the staff member signed in on (= <see cref="UserObjectId"/> of the device account).</summary>
    Guid? DeviceId { get; }

    Guid? StoreId { get; }

    /// <summary>Effective roles: the staff role plus the device role with a staff token, else the Entra token's roles.</summary>
    IReadOnlyCollection<string> Roles { get; }

    /// <summary>Whether the Entra account is a POS or KDS device account.</summary>
    bool IsDevice { get; }

    /// <summary>Manager who approved this request with an override token.</summary>
    Guid? OverrideStaffId { get; }

    /// <summary>A customer from the customer tenant (T36); <see cref="UserObjectId"/> is their External ID object id.</summary>
    bool IsCustomer => Roles.Contains(CoffeeShopRoles.Customer);

    /// <summary>The id recorded as actor: <see cref="StaffId"/>, else <see cref="UserObjectId"/>.</summary>
    string? ActorId => (StaffId ?? UserObjectId)?.ToString();

    bool IsInRole(string role) => Roles.Contains(role);
}

/// <summary><see cref="ICurrentUser"/> over a <see cref="ClaimsPrincipal"/> built by the CoffeeShop scheme.</summary>
public sealed class ClaimsCurrentUser(ClaimsPrincipal principal) : ICurrentUser
{
    public bool IsAuthenticated => principal.Identity?.IsAuthenticated == true;

    public Guid? UserObjectId => GuidClaim(CoffeeShopClaims.ObjectId);

    public Guid? StaffId => GuidClaim(CoffeeShopClaims.StaffId);

    public Guid? DeviceId => GuidClaim(CoffeeShopClaims.DeviceId);

    public Guid? StoreId => GuidClaim(CoffeeShopClaims.StoreId);

    public IReadOnlyCollection<string> Roles => [.. principal.FindAll(CoffeeShopClaims.Role).Select(c => c.Value).Distinct()];

    public bool IsDevice => Roles.Any(CoffeeShopRoles.Devices.Contains);

    public Guid? OverrideStaffId => GuidClaim(CoffeeShopClaims.OverrideStaffId);

    private Guid? GuidClaim(string type) => Guid.TryParse(principal.FindFirst(type)?.Value, out var id) ? id : null;
}

internal sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsCurrentUser User => new(accessor.HttpContext?.User ?? new ClaimsPrincipal());

    public bool IsAuthenticated => User.IsAuthenticated;

    public Guid? UserObjectId => User.UserObjectId;

    public Guid? StaffId => User.StaffId;

    public Guid? DeviceId => User.DeviceId;

    public Guid? StoreId => User.StoreId;

    public IReadOnlyCollection<string> Roles => User.Roles;

    public bool IsDevice => User.IsDevice;

    public Guid? OverrideStaffId => User.OverrideStaffId;
}

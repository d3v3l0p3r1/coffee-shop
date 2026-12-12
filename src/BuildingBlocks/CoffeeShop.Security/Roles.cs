namespace CoffeeShop.Security;

/// <summary>
/// App roles of the <c>coffeeshop-api</c> Entra app registration (T14) and the staff roles a PIN session carries.
/// </summary>
public static class CoffeeShopRoles
{
    public const string Cashier = nameof(Cashier);
    public const string Barista = nameof(Barista);
    public const string Manager = nameof(Manager);
    public const string Owner = nameof(Owner);
    public const string Admin = nameof(Admin);
    public const string PosDevice = nameof(PosDevice);
    public const string KdsDevice = nameof(KdsDevice);

    /// <summary>A customer signed in with the customer tenant (Entra External ID, T36). Never combined with a staff role.</summary>
    public const string Customer = nameof(Customer);

    /// <summary>Roles a staff profile (and so a staff token) can have.</summary>
    public static IReadOnlyList<string> Staff { get; } = [Cashier, Barista, Manager, Owner];

    /// <summary>Roles of device accounts (shared POS and KDS tablets).</summary>
    public static IReadOnlyList<string> Devices { get; } = [PosDevice, KdsDevice];

    /// <summary>Whether <paramref name="role"/> is a staff role (case-sensitive, as in tokens).</summary>
    public static bool IsStaffRole(string? role) => role is not null && Staff.Contains(role);
}

/// <summary>Claim types of the effective principal that <c>AddCoffeeShopAuthentication</c> builds.</summary>
public static class CoffeeShopClaims
{
    /// <summary>Entra object id of the signed-in account (user or device account).</summary>
    public const string ObjectId = "oid";

    /// <summary>Effective role, one claim per role.</summary>
    public const string Role = "roles";

    public const string StoreId = "store_id";

    /// <summary>Object id of the device account a staff member signed in on.</summary>
    public const string DeviceId = "device_id";

    /// <summary>Staff id from a valid staff token.</summary>
    public const string StaffId = "staff_id";

    /// <summary>Staff id of the manager whose override token approved this request.</summary>
    public const string OverrideStaffId = "override_staff_id";

    /// <summary>Role of the overriding manager.</summary>
    public const string OverrideRole = "override_role";
}

/// <summary>Request headers the API reads besides <c>Authorization</c>.</summary>
public static class CoffeeShopHeaders
{
    /// <summary>Staff session token from <c>POST /api/catalog/staff/pin-sessions</c>.</summary>
    public const string StaffToken = "X-Staff-Token";

    /// <summary>Manager staff token for one action that needs a manager (refunds, voids).</summary>
    public const string OverrideToken = "X-Override-Token";

    /// <summary>Store chosen by an Owner or Admin whose token has no <c>store_id</c>.</summary>
    public const string StoreId = "X-Store-Id";
}

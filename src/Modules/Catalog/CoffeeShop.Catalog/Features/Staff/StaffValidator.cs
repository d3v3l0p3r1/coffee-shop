using CoffeeShop.Security;

namespace CoffeeShop.Catalog.Features.Staff;

internal static class StaffValidator
{
    public const int MaxDisplayNameLength = 50;

    public static Dictionary<string, string[]> Validate(string? displayName, string? role, string? pin, bool pinRequired)
    {
        var errors = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(displayName) || displayName.Trim().Length > MaxDisplayNameLength)
        {
            errors["displayName"] = [$"Required, at most {MaxDisplayNameLength} characters (first name and initial)."];
        }

        if (!CoffeeShopRoles.IsStaffRole(role))
        {
            errors["role"] = [$"One of {string.Join(", ", CoffeeShopRoles.Staff)}."];
        }

        if ((pinRequired || pin is not null) && !PinHasher.IsValidFormat(pin))
        {
            errors["pin"] = ["4 to 6 digits."];
        }

        return errors;
    }

    /// <summary>Only an Owner or Admin may create, change or promote to an Owner profile.</summary>
    public static bool MayManage(ICurrentUser user, string role) =>
        role != CoffeeShopRoles.Owner || user.IsInRole(CoffeeShopRoles.Owner) || user.IsInRole(CoffeeShopRoles.Admin);
}

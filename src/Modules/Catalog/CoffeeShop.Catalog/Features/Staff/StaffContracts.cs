namespace CoffeeShop.Catalog.Features.Staff;

/// <summary>One entry of the POS/KDS roster. Never carries PIN data.</summary>
internal sealed record RosterEntry(Guid Id, string DisplayName, string Role);

/// <summary>A staff profile as managers see it. Never carries PIN data.</summary>
internal sealed record StaffResponse(
    Guid Id, string DisplayName, string Role, bool IsActive, Guid? EntraObjectId, DateTimeOffset? LockedUntil, DateTimeOffset PinSetAt)
{
    public static StaffResponse From(StaffMember s, DateTimeOffset now) =>
        new(s.Id, s.DisplayName, s.Role, s.IsActive, s.EntraObjectId, s.IsLocked(now) ? s.LockedUntil : null, s.PinSetAt);
}

/// <summary><c>POST /api/catalog/staff</c>. <see cref="Id"/> is optional and makes the call idempotent.</summary>
internal sealed record CreateStaffRequest(Guid? Id, string? DisplayName, string? Role, string? Pin, Guid? EntraObjectId);

/// <summary><c>PUT /api/catalog/staff/{id}</c>. <c>IsActive=false</c> deactivates the profile.</summary>
internal sealed record UpdateStaffRequest(string? DisplayName, string? Role, bool IsActive, Guid? EntraObjectId);

/// <summary><c>POST /api/catalog/staff/{id}/pin</c>.</summary>
internal sealed record SetPinRequest(string? Pin);

/// <summary><c>POST /api/catalog/staff/pin-sessions</c>.</summary>
internal sealed record PinSessionRequest(Guid StaffId, string? Pin);

/// <summary>Answer to a correct PIN: send <see cref="StaffToken"/> as <c>X-Staff-Token</c> until <see cref="ExpiresAt"/>.</summary>
internal sealed record PinSessionResponse(string StaffToken, DateTimeOffset ExpiresAt, RosterEntry Staff);

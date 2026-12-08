using CoffeeShop.Persistence;

namespace CoffeeShop.Catalog.Features.Staff;

/// <summary>
/// A staff profile of one store (T14, ADR-015): shown on the POS roster, signs in on a shared device with a PIN.
/// Managers and owners also have an Entra account (<see cref="EntraObjectId"/>).
/// </summary>
[Audited]
internal sealed class StaffMember : Entity, IStoreScoped, IAggregateRoot, IAuditable
{
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

    public StaffMember(Guid id) => Id = id;

    private StaffMember()
    {
    }

    public Guid StoreId { get; set; }

    /// <summary>First name and initial, shown on the POS.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Cashier, Barista, Manager or Owner.</summary>
    public string Role { get; set; } = string.Empty;

    public Guid? EntraObjectId { get; set; }

    [AuditIgnore]
    public byte[] PinHash { get; private set; } = [];

    [AuditIgnore]
    public byte[] PinSalt { get; private set; } = [];

    [AuditIgnore]
    public int PinIterations { get; private set; }

    /// <summary>When the PIN was last set: makes a PIN reset visible in the audit log without the PIN.</summary>
    public DateTimeOffset PinSetAt { get; private set; }

    [AuditIgnore]
    public int FailedAttempts { get; private set; }

    [AuditIgnore]
    public DateTimeOffset? LockedUntil { get; private set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }

    public bool IsLocked(DateTimeOffset now) => LockedUntil > now;

    /// <summary>Sets a new PIN (create, or reset by a Manager) and lifts a lockout.</summary>
    public void SetPin(string pin, DateTimeOffset now, int iterations = PinHasher.DefaultIterations)
    {
        (PinHash, PinSalt, PinIterations) = PinHasher.Hash(pin, iterations);
        PinSetAt = now.AddTicks(-(now.Ticks % 10));   // Postgres keeps microseconds: same value before and after a reload
        FailedAttempts = 0;
        LockedUntil = null;
    }

    /// <summary>
    /// Checks a PIN entered on a device. Five wrong PINs in a row lock the profile for five minutes; while locked even
    /// the right PIN is refused. A lock that has run out starts a new count.
    /// </summary>
    public PinCheck CheckPin(string pin, DateTimeOffset now)
    {
        if (IsLocked(now))
        {
            return PinCheck.Locked;
        }

        if (LockedUntil is not null)
        {
            LockedUntil = null;
            FailedAttempts = 0;
        }

        if (PinHasher.Verify(pin, PinHash, PinSalt, PinIterations))
        {
            FailedAttempts = 0;
            return PinCheck.Ok;
        }

        FailedAttempts++;
        if (FailedAttempts >= MaxFailedAttempts)
        {
            LockedUntil = now + LockoutDuration;
            return PinCheck.Locked;
        }

        return PinCheck.Wrong;
    }
}

internal enum PinCheck
{
    Ok,
    Wrong,
    Locked,
}

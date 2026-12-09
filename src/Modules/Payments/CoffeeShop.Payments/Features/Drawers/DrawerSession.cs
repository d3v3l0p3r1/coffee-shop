using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.Drawers;

/// <summary>
/// One cash drawer from opening float to count, on one POS device. At most one open session per device. Expected cash
/// = opening float + the sum of its <see cref="CashMovement"/>s; variance = counted − expected (T27 reports it).
/// </summary>
[Audited]
internal sealed class DrawerSession : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }

    /// <summary>The POS device (its Entra object id).</summary>
    public Guid DeviceId { get; set; }

    public DateTimeOffset OpenedAt { get; set; }
    public Guid? OpenedByStaffId { get; set; }
    public decimal OpeningFloat { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
    public Guid? ClosedByStaffId { get; set; }
    public decimal? CountedAmount { get; set; }
    public decimal? ExpectedAmount { get; set; }
    public decimal? Variance { get; set; }
    public string? Notes { get; set; }

    public bool IsOpen => ClosedAt is null;
}

internal enum CashMovementType
{
    /// <summary>A cash payment: the rounded amount due plus the cash tip.</summary>
    Sale,

    /// <summary>Cash paid back (T25); negative.</summary>
    Refund,

    /// <summary>Cash put into the drawer (change from the bank).</summary>
    PaidIn,

    /// <summary>Cash taken out (supplies, bank drop); negative.</summary>
    PaidOut,

    /// <summary>Cash tips paid out to staff; negative.</summary>
    TipOut,
}

/// <summary>Money into (positive) or out of (negative) a drawer.</summary>
internal sealed class CashMovement : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid DrawerSessionId { get; set; }
    public CashMovementType Type { get; set; }
    public decimal Amount { get; set; }
    public Guid? OrderId { get; set; }
    public Guid? PaymentId { get; set; }
    public Guid? StaffId { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset At { get; set; }
}

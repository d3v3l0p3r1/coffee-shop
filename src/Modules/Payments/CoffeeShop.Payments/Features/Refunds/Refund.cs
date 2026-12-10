using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.Refunds;

internal enum RefundStatus
{
    /// <summary>Card: sent to the PSP, waiting for its webhook. Cash: an automatic refund waiting to be paid out of a drawer.</summary>
    Pending,
    Succeeded,
    Failed,
}

/// <summary>
/// Money given back for an order (T25), by card through the PSP or cash from a drawer. The id comes from the POS and is
/// the PSP idempotency key; an automatic refund (paid order cancelled) gets an id derived from the order id.
/// <c>Amount</c> is the order money including <c>TaxRefunded</c>; the tip given back is <c>TipRefunded</c>, on top.
/// </summary>
[Audited]
internal sealed class Refund : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid OrderId { get; set; }
    public Guid PaymentId { get; set; }
    public PaymentMethod Method { get; set; }
    public RefundStatus Status { get; set; }
    public decimal Amount { get; set; }
    public decimal TaxRefunded { get; set; }
    public decimal TipRefunded { get; set; }
    public string Currency { get; set; } = "USD";

    /// <summary>The refunded units per order line (jsonb, <c>[{lineId, quantity}]</c>); every remaining unit for a full refund.</summary>
    public string Lines { get; set; } = "[]";

    /// <summary>True when the manager picked lines; false for a full refund.</summary>
    public bool ByLine { get; set; }

    public string Reason { get; set; } = "";
    public string? PspRefundId { get; set; }

    /// <summary>The staff member who issued it; null for an automatic refund (system).</summary>
    public Guid? IssuedByStaffId { get; set; }

    /// <summary>The issuer's first name, for the refund receipt (T26).</summary>
    public string? StaffName { get; set; }

    /// <summary>The manager who approved it: the override token's manager, or the issuer when they are a manager.</summary>
    public Guid? ApprovedByStaffId { get; set; }

    public Guid? DrawerSessionId { get; set; }
    public bool IsAutomatic { get; set; }
    public string? FailureMessage { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public decimal Total => Amount + TipRefunded;
}

using CoffeeShop.Persistence;

namespace CoffeeShop.Loyalty.Features.Points;

internal enum PointsReason
{
    /// <summary>Points for a completed order.</summary>
    Earn,

    /// <summary>Points taken back after a refund.</summary>
    Reverse,

    /// <summary>Points spent on a reward.</summary>
    Redeem,

    /// <summary>A confirmed reward given back (its order was cancelled).</summary>
    Restore,

    /// <summary>A manual correction.</summary>
    Adjust,
}

/// <summary>One movement of points. Append-only; the balance is the sum. Kept after erasure (no personal data).</summary>
internal sealed class PointsEntry : Entity
{
    public Guid StoreId { get; set; }

    public Guid CustomerId { get; set; }

    public Guid? OrderId { get; set; }

    public Guid? RedemptionId { get; set; }

    public int Delta { get; set; }

    public PointsReason Reason { get; set; }

    public DateTimeOffset At { get; set; }
}

/// <summary>Current points of a customer: Σ <see cref="PointsEntry.Delta"/>. May go below zero after a refund of points already spent.</summary>
internal sealed class Balance : IAggregateRoot
{
    public Guid CustomerId { get; set; }

    public int Points { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// What Loyalty knows of an order: its net sales (line totals before tax) once completed, and what was refunded.
/// Points for the order = ⌊(net − refunded) × rate⌋; each event moves the earned points to that target, so a refund
/// before or after completion, or several refunds, end in the same place.
/// </summary>
internal sealed class LoyaltyOrder : IAggregateRoot
{
    public Guid OrderId { get; set; }

    public Guid StoreId { get; set; }

    public Guid? CustomerId { get; set; }

    public bool Completed { get; set; }

    public decimal NetSales { get; set; }

    public decimal Refunded { get; set; }

    /// <summary>Points currently earned for this order (Σ of its Earn and Reverse entries).</summary>
    public int Points { get; set; }
}

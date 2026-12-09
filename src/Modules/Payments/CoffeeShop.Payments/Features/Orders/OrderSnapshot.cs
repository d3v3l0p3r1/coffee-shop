using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.Orders;

internal enum SnapshotStatus
{
    Open,
    Paid,
    Cancelled,
}

/// <summary>What Payments knows of an order, from <c>OrderCreated</c>: the amount due and the tax breakdown (receipts, T26).</summary>
internal sealed class OrderSnapshot : IStoreScoped
{
    public Guid OrderId { get; set; }
    public Guid StoreId { get; set; }
    public int OrderNumber { get; set; }
    public DateOnly BusinessDate { get; set; }
    public OrderChannel Channel { get; set; }
    public ConsumptionMode ConsumptionMode { get; set; }
    public Guid? CustomerId { get; set; }

    /// <summary>The order lines as in the event (jsonb).</summary>
    public string Lines { get; set; } = "[]";

    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxableSubtotal { get; set; }
    public decimal ExemptSubtotal { get; set; }
    public decimal TaxRate { get; set; }
    public decimal TaxTotal { get; set; }
    public decimal Total { get; set; }
    public string Currency { get; set; } = "USD";
    public SnapshotStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

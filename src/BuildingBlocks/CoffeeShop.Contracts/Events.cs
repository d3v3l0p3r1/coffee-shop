namespace CoffeeShop.Contracts;

public sealed record OrderLine(Guid MenuItemId, string Name, string Size, int Quantity, decimal UnitPrice);

/// <summary>A customer placed an order. Payments charges it.</summary>
[Topic(Topics.OrderPlaced)]
public sealed record OrderPlaced(
    Guid OrderId, string? CustomerId, Guid StoreId, IReadOnlyList<OrderLine> Lines, decimal Total, string Currency)
    : IntegrationEvent;

/// <summary>The barista handed the order over. Inventory deducts stock, Loyalty awards points.</summary>
[Topic(Topics.OrderCompleted)]
public sealed record OrderCompleted(
    Guid OrderId, string? CustomerId, Guid StoreId, IReadOnlyList<OrderLine> Lines, decimal Total, string Currency)
    : IntegrationEvent;

[Topic(Topics.PaymentCompleted)]
public sealed record PaymentCompleted(Guid PaymentId, Guid OrderId, decimal Amount, string Currency) : IntegrationEvent;

[Topic(Topics.PaymentFailed)]
public sealed record PaymentFailed(Guid PaymentId, Guid OrderId, string Reason) : IntegrationEvent;

/// <summary>An ingredient dropped to or below its reorder threshold in a store.</summary>
[Topic(Topics.StockLow)]
public sealed record StockLow(Guid StoreId, Guid IngredientId, string Name, decimal Quantity, decimal ReorderThreshold, string Unit)
    : IntegrationEvent;

[Topic(Topics.MenuItemChanged)]
public sealed record MenuItemChanged(Guid MenuItemId, string Name, bool IsAvailable) : IntegrationEvent;

public static class Topics
{
    public const string OrderPlaced = "ordering.order-placed";
    public const string OrderCompleted = "ordering.order-completed";
    public const string PaymentCompleted = "payments.payment-completed";
    public const string PaymentFailed = "payments.payment-failed";
    public const string StockLow = "inventory.stock-low";
    public const string MenuItemChanged = "catalog.menu-item-changed";
}

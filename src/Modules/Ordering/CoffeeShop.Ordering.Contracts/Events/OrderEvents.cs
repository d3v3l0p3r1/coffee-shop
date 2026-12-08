using CoffeeShop.Messaging;

namespace CoffeeShop.Ordering.Contracts.Events;

/// <summary>
/// An order was created and waits for payment (status Pending). Payments uses it for the amount due and the
/// tax breakdown. Key = orderId.
/// </summary>
[EventType("coffeeshop.ordering.OrderCreated.v1", Topic = OrderingTopics.OrderEvents)]
public sealed record OrderCreated(
    Guid OrderId,
    int OrderNumber,
    OrderChannel Channel,
    ConsumptionMode ConsumptionMode,
    Guid? CustomerId,
    IReadOnlyList<OrderLine> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxableSubtotal,
    decimal ExemptSubtotal,
    decimal TaxRate,
    decimal TaxTotal,
    decimal Total,
    string Currency,
    Guid? CreatedByStaffId,
    Guid? LoyaltyRedemptionId) : IntegrationEvent;

/// <summary>The order is paid; Barista creates a ticket. <c>TicketLabel</c> is an optional cup name, max 20 chars. <c>CustomerId</c> (added in T19, optional) lets Barista name the customer on <c>OrderReady</c>.</summary>
[EventType("coffeeshop.ordering.OrderPlaced.v1", Topic = OrderingTopics.OrderEvents)]
public sealed record OrderPlaced(
    Guid OrderId,
    int OrderNumber,
    OrderChannel Channel,
    ConsumptionMode ConsumptionMode,
    string? TicketLabel,
    IReadOnlyList<OrderLine> Lines,
    DateTimeOffset PaidAt,
    Guid? LoyaltyRedemptionId,
    DateTimeOffset? PickupAt,
    Guid? CustomerId = null) : IntegrationEvent;

/// <summary>Why an order was cancelled.</summary>
public enum OrderCancelReason
{
    PaymentFailed,
    PaymentTimeout,
    CancelledByStaff,
    CancelledByCustomer,
    PaymentAfterCancel,
}

/// <summary>The order was cancelled. If <c>WasPaid</c>, Payments refunds it (T25).</summary>
[EventType("coffeeshop.ordering.OrderCancelled.v1", Topic = OrderingTopics.OrderEvents)]
public sealed record OrderCancelled(Guid OrderId, OrderCancelReason Reason, bool WasPaid) : IntegrationEvent;

/// <summary>The order was handed over. Inventory deducts stock, Loyalty earns points.</summary>
[EventType("coffeeshop.ordering.OrderCompleted.v1", Topic = OrderingTopics.OrderEvents)]
public sealed record OrderCompleted(
    Guid OrderId,
    OrderChannel Channel,
    Guid? CustomerId,
    IReadOnlyList<OrderLine> Lines,
    decimal Total,
    string Currency,
    DateTimeOffset CompletedAt) : IntegrationEvent;

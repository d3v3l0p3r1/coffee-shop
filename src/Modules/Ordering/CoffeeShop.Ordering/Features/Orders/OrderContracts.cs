using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>A discount on a line or the whole order; needs a Manager or an override token.</summary>
internal sealed record DiscountRequest(DiscountType Type, decimal Value, string? Reason);

internal sealed record ModifierRequest(Guid OptionId, int? Quantity);

internal sealed record OrderLineRequest(
    Guid LineId, Guid MenuItemId, string? SizeCode, int Quantity, List<ModifierRequest>? Modifiers, string? Notes, DiscountRequest? Discount);

/// <summary>
/// Body of <c>POST /orders</c> and <c>POST /orders/quote</c>. Client prices are never read. <c>RecordedAt</c> marks a
/// paper-slip order entered after an outage (Manager, at most 72 h back). <c>LoyaltyRedemptionId</c> (T36) applies a reward
/// the customer reserved in the Loyalty module; it needs <c>CustomerId</c> of the same customer and no manager.
/// </summary>
internal sealed record CreateOrderRequest(
    Guid OrderId,
    ConsumptionMode ConsumptionMode,
    string? TicketLabel,
    Guid? CustomerId,
    List<OrderLineRequest>? Lines,
    DiscountRequest? OrderDiscount,
    DateTimeOffset? RecordedAt,
    Guid? LoyaltyRedemptionId = null)
{
    public const int MaxTicketLabel = 20;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasDiscount => OrderDiscount is not null || (Lines ?? []).Any(l => l.Discount is not null);

    public PricingInput ToPricing() => new(
        ConsumptionMode,
        [
            .. (Lines ?? []).Select(l => new PricingLine(
                l.LineId, l.MenuItemId, l.SizeCode, l.Quantity,
                [.. (l.Modifiers ?? []).Select(m => new ModifierChoice(m.OptionId, m.Quantity ?? 1))],
                l.Notes, l.Discount is { } d ? new Discount(d.Type, d.Value) : null)),
        ],
        OrderDiscount is { } od ? new Discount(od.Type, od.Value) : null);
}

internal sealed record CancelOrderRequest(OrderCancelReason? Reason);

internal sealed record OrderLineResponse(
    Guid LineId,
    Guid MenuItemId,
    string Name,
    string SizeCode,
    int Quantity,
    decimal UnitPrice,
    IReadOnlyList<OrderLineModifier> Modifiers,
    decimal LineDiscount,
    decimal LineTotal,
    TaxCategory TaxCategory,
    bool Taxable,
    Guid? ComboId,
    Station Station,
    string? Notes);

/// <summary>Result of a quote: the order as it would be priced now. Nothing is stored.</summary>
internal sealed record QuoteResponse(
    DateOnly BusinessDate,
    IReadOnlyList<OrderLineResponse> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxableSubtotal,
    decimal ExemptSubtotal,
    decimal TaxRate,
    decimal TaxTotal,
    decimal Total,
    string Currency)
{
    public static QuoteResponse From(PricedOrder priced) => new(
        priced.BusinessDate,
        [.. priced.Lines.Select(l => new OrderLineResponse(
            l.LineId, l.MenuItemId, l.Name, l.SizeCode, l.Quantity, l.UnitPrice, l.Modifiers, l.LineDiscount, l.LineTotal,
            l.TaxCategory, l.Taxable, l.ComboId, l.Station, l.Notes))],
        priced.Subtotal, priced.DiscountTotal, priced.TaxableSubtotal, priced.ExemptSubtotal, priced.TaxRate, priced.TaxTotal, priced.Total, priced.Currency);
}

internal sealed record OrderResponse(
    Guid Id,
    int OrderNumber,
    DateOnly BusinessDate,
    OrderChannel Channel,
    ConsumptionMode ConsumptionMode,
    OrderStatus Status,
    Guid? CustomerId,
    string? TicketLabel,
    IReadOnlyList<OrderLineResponse> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxableSubtotal,
    decimal ExemptSubtotal,
    decimal TaxRate,
    decimal TaxTotal,
    decimal Total,
    string Currency,
    decimal AmountPaid,
    PriceSource PriceSource,
    DateTimeOffset? RecordedAt,
    Guid? CreatedByStaffId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt,
    DateTimeOffset? InProgressAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? CancelledAt,
    OrderCancelReason? CancelReason,
    Guid? LoyaltyRedemptionId)
{
    public static OrderResponse From(Order o) => new(
        o.Id, o.OrderNumber, o.BusinessDate, o.Channel, o.ConsumptionMode, o.Status, o.CustomerId, o.TicketLabel,
        [.. o.Lines.OrderBy(l => l.Position).Select(l => new OrderLineResponse(
            l.Id, l.MenuItemId, l.Name, l.SizeCode, l.Quantity, l.UnitPrice, l.ModifierList, l.LineDiscount, l.LineTotal,
            l.TaxCategory, l.Taxable, l.ComboId, l.Station, l.Notes))],
        o.Subtotal, o.DiscountTotal, o.TaxableSubtotal, o.ExemptSubtotal, o.TaxRate, o.TaxTotal, o.Total, o.Currency, o.Covered,
        o.PriceSource, o.RecordedAt, o.CreatedByStaffId, o.CreatedAt, o.PaidAt, o.InProgressAt, o.CompletedAt, o.CancelledAt, o.CancelReason, o.LoyaltyRedemptionId);
}

/// <summary>Summary row of <c>GET /orders</c>.</summary>
internal sealed record OrderSummary(
    Guid Id, int OrderNumber, DateOnly BusinessDate, OrderStatus Status, ConsumptionMode ConsumptionMode, string? TicketLabel, decimal Total, string Currency, DateTimeOffset CreatedAt);

internal sealed record OrderPage(IReadOnlyList<OrderSummary> Items, Guid? NextCursor);

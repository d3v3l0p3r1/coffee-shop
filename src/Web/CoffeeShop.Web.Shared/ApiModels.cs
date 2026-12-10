using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;

namespace CoffeeShop.Web.Shared;

// Client copies of the host's request and response bodies (the server types are internal to their modules). Names and
// shapes follow the JSON of /bff/pos/bootstrap, /api/catalog and /api/ordering (camelCase, enums as strings).

/// <summary><c>GET /bff/pos/bootstrap</c>.</summary>
public sealed record PosBootstrap(MenuDto Menu, StoreDto? Store, IReadOnlyList<StaffRosterEntryDto> Roster, DateTimeOffset ServerTime);

public sealed record PinSessionRequest(Guid StaffId, string Pin);

public sealed record PinSessionResponse(string StaffToken, DateTimeOffset ExpiresAt, StaffRosterEntryDto Staff);

public sealed record AvailabilityRequest(bool IsAvailable, string? Reason);

public sealed record ModifierRequest(Guid OptionId, int? Quantity);

public sealed record OrderLineRequest(Guid LineId, Guid MenuItemId, string? SizeCode, int Quantity, IReadOnlyList<ModifierRequest> Modifiers, string? Notes);

/// <summary><c>RecordedAt</c> (a manager, T24) enters a paper-slip sale from an outage at its original time.</summary>
public sealed record CreateOrderRequest(Guid OrderId, ConsumptionMode ConsumptionMode, string? TicketLabel, IReadOnlyList<OrderLineRequest> Lines, DateTimeOffset? RecordedAt = null);

public sealed record CancelOrderRequest(OrderCancelReason Reason);

public sealed record OrderLineResponse(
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

/// <summary><c>POST /api/ordering/orders/quote</c>: the order as the server prices it. The POS shows these numbers only.</summary>
public sealed record QuoteResponse(
    DateOnly BusinessDate,
    IReadOnlyList<OrderLineResponse> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxableSubtotal,
    decimal ExemptSubtotal,
    decimal TaxRate,
    decimal TaxTotal,
    decimal Total,
    string Currency);

/// <summary>Order states (Ordering's state machine, T18).</summary>
public enum OrderStatus
{
    Pending,
    Paid,
    InProgress,
    Completed,
    Cancelled,
}

public sealed record OrderResponse(
    Guid Id,
    int OrderNumber,
    DateOnly BusinessDate,
    ConsumptionMode ConsumptionMode,
    OrderStatus Status,
    string? TicketLabel,
    IReadOnlyList<OrderLineResponse> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxTotal,
    decimal Total,
    string Currency,
    decimal AmountPaid,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PaidAt,
    DateTimeOffset? CancelledAt,
    OrderCancelReason? CancelReason);

public sealed record OrderSummary(
    Guid Id, int OrderNumber, DateOnly BusinessDate, OrderStatus Status, ConsumptionMode ConsumptionMode, string? TicketLabel, decimal Total, string Currency, DateTimeOffset CreatedAt);

public sealed record OrderPage(IReadOnlyList<OrderSummary> Items, Guid? NextCursor);

/// <summary>Pushed by <c>/hubs/orders</c> on every status change.</summary>
public sealed record OrderStatusChanged(Guid OrderId, int OrderNumber, OrderStatus Status, DateTimeOffset At);

/// <summary>
/// <c>POST /api/payments/cash-payments</c> (T24): the POS generates the payment id. <c>RecordedAt</c> and
/// <c>DrawerSessionId</c> are for a manager entering paper slips.
/// </summary>
public sealed record CashPaymentRequest(
    Guid PaymentId, Guid OrderId, decimal AmountTendered, decimal TipAmount = 0, DateTimeOffset? RecordedAt = null, Guid? DrawerSessionId = null);

/// <summary>A cash drawer session with its running expected cash (<c>/api/payments/drawer-sessions</c>).</summary>
public sealed record DrawerSession(
    Guid Id,
    Guid DeviceId,
    DateTimeOffset OpenedAt,
    Guid? OpenedByStaffId,
    decimal OpeningFloat,
    decimal CashSales,
    decimal PaidIn,
    decimal PaidOut,
    decimal Expected,
    DateTimeOffset? ClosedAt,
    Guid? ClosedByStaffId,
    decimal? CountedAmount,
    decimal? Variance,
    string? Notes,
    decimal Refunds = 0);

public enum CashMovementType
{
    Sale,
    Refund,
    PaidIn,
    PaidOut,
    TipOut,
}

public sealed record OpenDrawerRequest(Guid Id, decimal OpeningFloat);

public sealed record DrawerMovementRequest(Guid Id, CashMovementType Type, decimal Amount, string Reason);

public sealed record CloseDrawerRequest(decimal CountedAmount, string? Notes);

/// <summary>A card reader of the store (<c>GET /api/payments/terminals</c>).</summary>
public sealed record CardTerminal(Guid Id, string Label, Guid? PairedDeviceId, bool IsActive, bool IsPairedWithMe);

/// <summary><c>POST /api/payments/terminal-payments</c>: the POS generates the payment id (UUIDv7) for each attempt.</summary>
public sealed record StartCardPaymentRequest(Guid PaymentId, Guid OrderId, Guid TerminalId);

public enum PaymentStatus
{
    Initiated,
    Processing,
    Succeeded,
    Failed,
    Cancelled,
}

public enum PaymentFailureReason
{
    Declined,
    Timeout,
    CancelledAtTerminal,
    Error,
}

/// <summary>A payment as Payments returns it.</summary>
public sealed record PaymentInfo(
    Guid Id,
    Guid OrderId,
    PaymentMethod Method,
    PaymentStatus Status,
    decimal AmountDue,
    decimal AmountCollected,
    decimal TipAmount,
    string Currency,
    string? CardBrand,
    string? CardLast4,
    PaymentFailureReason? FailureReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    decimal RoundingAdjustment = 0,
    decimal? CashTendered = null,
    decimal? ChangeGiven = null);

/// <summary>Refunded units of one order line.</summary>
public sealed record RefundLine(Guid LineId, int Quantity);

public enum RefundStatus
{
    Pending,
    Succeeded,
    Failed,
}

/// <summary>
/// <c>POST /api/payments/refunds</c> (T25): the POS generates the refund id. <c>Lines</c> null = the whole order.
/// <c>Method</c> null = back the way it was paid.
/// </summary>
public sealed record CreateRefundRequest(
    Guid RefundId, Guid OrderId, IReadOnlyList<RefundLine>? Lines, bool RefundTip, string Reason, PaymentMethod? Method = null);

/// <summary>A refund as Payments returns it. <c>Amount</c> includes the tax; <c>Total</c> adds the tip.</summary>
public sealed record RefundInfo(
    Guid Id,
    Guid OrderId,
    Guid PaymentId,
    PaymentMethod Method,
    RefundStatus Status,
    decimal Amount,
    decimal TaxRefunded,
    decimal TipRefunded,
    decimal Total,
    IReadOnlyList<RefundLine>? Lines,
    string Reason,
    bool IsAutomatic,
    Guid? IssuedByStaffId,
    Guid? ApprovedByStaffId,
    Guid? DrawerSessionId,
    string? FailureMessage,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public enum ReceiptDelivery
{
    Print,
    Email,
    None,
}

/// <summary><c>POST /api/payments/receipts/{orderId}/deliver</c> (T26): <c>ReceiptId</c> picks a refund receipt.</summary>
public sealed record DeliverReceiptRequest(ReceiptDelivery Via, string? Email = null, Guid? ReceiptId = null);

/// <summary>A receipt: the document the POS prints, and a short-lived PDF link (reprint).</summary>
public sealed record ReceiptInfo(
    Guid Id, Guid OrderId, Guid? RefundId, string ReceiptNumber, string Kind, ReceiptDocument Document, string? PdfUrl,
    ReceiptDelivery DeliveredVia, DateTimeOffset CreatedAt);

/// <summary>Every printed value of a receipt, final (Payments builds it). <c>Kind</c> is <c>Sale</c> or <c>Refund</c>.</summary>
public sealed record ReceiptDocument(
    string Kind,
    string ReceiptNumber,
    string? OriginalReceiptNumber,
    ReceiptStore Store,
    DateTimeOffset IssuedAt,
    string LocalTime,
    int OrderNumber,
    string? Cashier,
    string Mode,
    IReadOnlyList<ReceiptLine> Lines,
    decimal Subtotal,
    decimal Discounts,
    decimal TaxableSales,
    string TaxLabel,
    decimal Tax,
    decimal Total,
    ReceiptPayment Payment,
    decimal Tip,
    ReceiptRefund? Refund,
    string? Footer,
    string Currency);

public sealed record ReceiptStore(string Name, string? Address, string? Phone, string? CertificateOfAuthority);

public sealed record ReceiptLine(int Quantity, string Name, string? Size, IReadOnlyList<ReceiptModifier> Modifiers, decimal Amount, bool Taxable);

public sealed record ReceiptModifier(string Name, int Quantity, decimal Price);

public sealed record ReceiptPayment(
    string Method, string? CardBrand, string? CardLast4, string? PspReference, decimal CashRounding, decimal AmountPaid, decimal? Tendered, decimal? Change);

public sealed record ReceiptRefund(decimal Amount, decimal TaxRefunded, decimal TipRefunded, decimal Total, string Reason);


/// <summary>A day close (T27): <c>Status</c> is <c>Closed</c> (the Z report in force) or <c>Superseded</c> (reopened by an owner).</summary>
public sealed record DayCloseInfo(
    Guid Id, DateOnly BusinessDate, int Version, string Status, DateTimeOffset ClosedAt, Guid? ClosedBy,
    DateTimeOffset? ReopenedAt, Guid? ReopenedBy, string? ReopenReason, ZReport Report);

/// <summary>The X report of a day: live figures, what stops the close, and the Z report in force when the day is closed.</summary>
public sealed record DayPreview(ZReport Report, IReadOnlyList<string> Blockers, DayCloseInfo? Closed);

/// <summary><c>POST /api/payments/day-closes</c>; null = today's business date.</summary>
public sealed record CloseDayRequest(DateOnly? BusinessDate);

/// <summary><c>POST /api/payments/day-closes/{id}/reopen</c> (owner).</summary>
public sealed record ReopenDayRequest(string Reason);

/// <summary>The Z report as Payments stores it (mirror of the module's record).</summary>
public sealed record ZReport(
    Guid StoreId,
    string? StoreName,
    DateOnly BusinessDate,
    int Version,
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    string Currency,
    DateTimeOffset GeneratedAt,
    ZSales Sales,
    ZPayments Payments,
    ZTips Tips,
    ZRefunds Refunds,
    ZCancellations Cancellations,
    ZDrawers Drawers,
    ZPsp Psp,
    decimal NetTaxDue);

/// <summary><c>ByCategory</c> (T28): net sales per tax category, taxed and exempt; null in reports closed before it.</summary>
public sealed record ZSales(
    int OrdersCount, decimal GrossSales, decimal Discounts, decimal NetSales, decimal TaxableSales, decimal ExemptSales, decimal TaxCollected, decimal TotalWithTax,
    IReadOnlyList<ZCategory>? ByCategory = null);

public sealed record ZCategory(string TaxCategory, decimal Taxable, decimal Exempt);

public sealed record ZMethod(string Method, int Count, decimal Amount, decimal Tips, decimal Total);

public sealed record ZPayments(IReadOnlyList<ZMethod> ByMethod, decimal CardTotal, decimal CashCollected, decimal CashRounding);

public sealed record ZStaffTips(Guid? StaffId, string StaffName, decimal CardTips, decimal CashTips, int OrdersCount, decimal Total);

public sealed record ZTips(decimal CardTips, decimal CashTips, decimal Total, IReadOnlyList<ZStaffTips> ByStaff);

public sealed record ZRefunds(int Count, decimal Amount, decimal TaxRefunded, decimal TipsRefunded, decimal Total, IReadOnlyList<ZMethod> ByMethod, int PendingCount);

public sealed record ZCancellations(int Unpaid, int Paid);

public sealed record ZDrawer(
    Guid Id, Guid DeviceId, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, decimal OpeningFloat, decimal CashSales, decimal CashRefunds,
    decimal PaidIn, decimal PaidOut, decimal TipOut, decimal Expected, decimal? Counted, decimal? Variance);

public sealed record ZDrawers(IReadOnlyList<ZDrawer> Sessions, decimal Expected, decimal Counted, decimal Variance);

public sealed record ZPsp(bool Checked, string? Error, decimal OurCardTotal, decimal PspCardTotal, decimal Difference, IReadOnlyList<ZPspMismatch> Unmatched);

public sealed record ZPspMismatch(string PspReference, Guid? PaymentId, decimal? Ours, decimal? Psp, string Problem);

using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;

namespace CoffeeShop.Payments.Features.Refunds;

/// <summary>
/// Body of <c>POST /refunds</c>. <c>Lines</c> null = full refund. <c>Method</c> defaults to the payment's; a cash refund of
/// a card payment needs an owner, a card refund of a cash payment is not possible.
/// </summary>
internal sealed record RefundRequestBody(
    Guid RefundId, Guid OrderId, IReadOnlyList<RefundLine>? Lines, bool RefundTip, string? Reason, PaymentMethod? Method);

internal sealed record RefundResponse(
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
    DateTimeOffset? CompletedAt)
{
    public static RefundResponse From(Refund r) => new(
        r.Id, r.OrderId, r.PaymentId, r.Method, r.Status, r.Amount, r.TaxRefunded, r.TipRefunded, r.Total,
        r.ByLine ? RefundService.LinesOf(r) : null, r.Reason, r.IsAutomatic, r.IssuedByStaffId, r.ApprovedByStaffId,
        r.DrawerSessionId, r.FailureMessage, r.CreatedAt, r.CompletedAt);
}

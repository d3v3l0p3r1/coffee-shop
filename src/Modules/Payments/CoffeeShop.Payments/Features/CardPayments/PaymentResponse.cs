using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;

namespace CoffeeShop.Payments.Features.CardPayments;

internal sealed record StartTerminalPaymentRequest(Guid PaymentId, Guid OrderId, Guid TerminalId);

/// <summary>A payment as the POS sees it: no PSP or reader ids. Cash adds the rounding, the amount tendered and the change.</summary>
internal sealed record PaymentResponse(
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
    decimal RoundingAdjustment,
    decimal? CashTendered,
    decimal? ChangeGiven)
{
    public static PaymentResponse From(Payment p) => new(
        p.Id, p.OrderId, p.Method, p.Status, p.AmountDue, p.AmountCollected, p.TipAmount, p.Currency, p.CardBrand, p.CardLast4,
        p.FailureReason, p.CreatedAt, p.CompletedAt, p.RoundingAdjustment, p.CashTendered, p.ChangeGiven);
}

using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Payments.Contracts.Events;

/// <summary>Topics owned by the Payments module.</summary>
public static class PaymentsTopics
{
    /// <summary>Payment, refund and receipt events, key = orderId, 4 partitions.</summary>
    public const string PaymentEvents = "payments.payment-events.v1";
}

/// <summary>
/// A payment succeeded. <c>AmountCollected = AmountDue − RoundingAdjustment</c> (cash rounding, adjustment ≥ 0).
/// Tips are separate and never taxed. Key = orderId.
/// </summary>
[EventType("coffeeshop.payments.PaymentSucceeded.v1", Topic = PaymentsTopics.PaymentEvents)]
public sealed record PaymentSucceeded(
    Guid PaymentId,
    Guid OrderId,
    PaymentMethod Method,
    decimal AmountDue,
    decimal AmountCollected,
    decimal RoundingAdjustment,
    decimal TipAmount,
    string Currency,
    string? PspReference,
    string? CardBrand,
    string? CardLast4,
    Guid? StaffId) : IntegrationEvent;

/// <summary>Why a payment failed.</summary>
public enum PaymentFailureReason
{
    Declined,
    Timeout,
    CancelledAtTerminal,
    Error,
}

/// <summary>A payment failed. A declined card leaves the order Pending (retry or cash). Key = orderId.</summary>
[EventType("coffeeshop.payments.PaymentFailed.v1", Topic = PaymentsTopics.PaymentEvents)]
public sealed record PaymentFailed(
    Guid PaymentId, Guid OrderId, PaymentMethod Method, PaymentFailureReason Reason, bool Retryable) : IntegrationEvent;

/// <summary>A refunded quantity of one order line.</summary>
public sealed record RefundLine(Guid LineId, int Quantity);

/// <summary>Money was refunded. <c>Lines</c> is null for an amount-only refund. Key = orderId.</summary>
[EventType("coffeeshop.payments.RefundIssued.v1", Topic = PaymentsTopics.PaymentEvents)]
public sealed record RefundIssued(
    Guid RefundId,
    Guid PaymentId,
    Guid OrderId,
    Guid? CustomerId,
    decimal Amount,
    decimal TaxRefunded,
    IReadOnlyList<RefundLine>? Lines,
    string Reason,
    PaymentMethod Method,
    Guid IssuedByStaffId) : IntegrationEvent;

/// <summary>How a receipt was delivered.</summary>
public enum ReceiptDelivery
{
    Print,
    Email,
    None,
}

/// <summary>A receipt was issued. Never contains an email address. Key = orderId.</summary>
[EventType("coffeeshop.payments.ReceiptIssued.v1", Topic = PaymentsTopics.PaymentEvents)]
public sealed record ReceiptIssued(
    Guid ReceiptId, Guid OrderId, string ReceiptNumber, ReceiptDelivery DeliveredVia, Guid? CustomerId) : IntegrationEvent;

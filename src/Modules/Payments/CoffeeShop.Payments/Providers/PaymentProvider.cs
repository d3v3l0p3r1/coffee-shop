using CoffeeShop.Payments.Contracts.Events;
using Microsoft.AspNetCore.Http;

namespace CoffeeShop.Payments.Providers;

/// <summary>A card payment to start on a terminal: the amount before tip, in minor units (cents).</summary>
internal sealed record StartTerminalPayment(Guid PaymentId, Guid OrderId, Guid StoreId, long AmountCents, string Currency, string ReaderId);

/// <summary>The PSP's id of the started payment (Stripe: the PaymentIntent id).</summary>
internal sealed record StartResult(string PspReference);

internal enum PspStatus
{
    /// <summary>Still on the reader (or not presented yet).</summary>
    Pending,
    Succeeded,
    Failed,
    Canceled,
}

/// <summary>
/// The PSP's view of a payment, the source of truth. <see cref="AmountCents"/> includes the tip; brand and last 4 are
/// the only card data that ever leave the PSP.
/// </summary>
internal sealed record PspPayment(
    string PspReference, PspStatus Status, long AmountCents, long TipCents, string? CardBrand, string? CardLast4, PaymentFailureReason? FailureReason);

/// <summary>
/// A verified webhook: its id (for de-duplication), type, the payment it is about (null for types we do not use) and,
/// for reader failures where the payment itself stays open, why it failed. Refund events (T25) carry the PSP's refund id.
/// </summary>
internal sealed record PspWebhook(string EventId, string Type, string? PspReference, PaymentFailureReason? Failure, string? PspRefundId = null);

/// <summary>A refund of a card payment (T25): the amount in cents; the refund id is the idempotency key.</summary>
internal sealed record RefundRequest(Guid RefundId, string PspReference, long AmountCents, string Currency);

internal enum PspRefundStatus
{
    Pending,
    Succeeded,
    Failed,
}

/// <summary>The PSP's view of a refund; <c>RefundId</c> is ours, from the refund's metadata.</summary>
internal sealed record PspRefund(string PspRefundId, PspRefundStatus Status, string? FailureReason, Guid? RefundId = null);

/// <summary>
/// A settled card charge at the PSP (T27 reconciliation): the payment reference, the amount charged with the tip, the
/// store from the payment's metadata (null when unknown) and when it was charged.
/// </summary>
internal sealed record PspCharge(string PspReference, long AmountCents, Guid? StoreId, DateTimeOffset At);

/// <summary>Thrown by <see cref="IPaymentProvider.ParseAndVerifyWebhook"/> for a missing or wrong signature.</summary>
internal sealed class PspSignatureException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Thrown when the PSP refuses or cannot be reached; the message is safe to log and show.</summary>
internal sealed class PspException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// The card provider (T23): Stripe Terminal, server-driven, or the fake one for local runs, tests and the Azure
/// environment before go-live. Card data never passes through here.
/// </summary>
internal interface IPaymentProvider
{
    /// <summary>Route segment of the webhook: <c>/webhooks/psp/{Name}</c>.</summary>
    string Name { get; }

    /// <summary>Creates the payment at the PSP (idempotency key = payment id) and hands it to the reader, with on-reader tipping.</summary>
    Task<StartResult> StartTerminalPaymentAsync(StartTerminalPayment command, CancellationToken cancellationToken);

    /// <summary>Stops whatever the reader is doing (the customer has not paid yet).</summary>
    Task CancelTerminalActionAsync(string readerId, CancellationToken cancellationToken);

    /// <summary>Reads the payment from the PSP (webhooks and the reconciliation job).</summary>
    Task<PspPayment> GetPaymentAsync(string pspReference, CancellationToken cancellationToken);

    /// <summary>Refunds part or all of a card payment back to the card (idempotency key = refund id).</summary>
    Task<PspRefund> RefundAsync(RefundRequest request, CancellationToken cancellationToken);

    /// <summary>Reads a refund from the PSP (refund webhooks).</summary>
    Task<PspRefund> GetRefundAsync(string pspRefundId, CancellationToken cancellationToken);

    /// <summary>Succeeded card charges created in [<paramref name="from"/>, <paramref name="to"/>) (day close, T27).</summary>
    Task<IReadOnlyList<PspCharge>> ListChargesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken);

    /// <summary>Checks the signature and reads the event; throws <see cref="PspSignatureException"/> when it is wrong.</summary>
    PspWebhook ParseAndVerifyWebhook(string body, IHeaderDictionary headers);
}

/// <summary>Amounts in minor units. USD only in the MVP: 2 decimals.</summary>
internal static class Cents
{
    public static long From(decimal amount) =>
        decimal.Round(amount, 2) == amount
            ? (long)(amount * 100m)
            : throw new ArgumentOutOfRangeException(nameof(amount), amount, "Amounts have at most 2 decimals.");

    public static decimal ToAmount(long cents) => cents / 100m;
}

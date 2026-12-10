using CoffeeShop.Messaging;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.CardPayments;

/// <summary>
/// Applies what the PSP says to a payment and publishes the result (through the outbox, in the caller's transaction).
/// The PSP is the source of truth: a success is recorded even after a timeout or a cancel, because the money was taken.
/// The caller saves.
/// </summary>
internal sealed partial class PaymentSettlement(
    PaymentsDbContext db, IEventPublisher events, ReceiptService receipts, PaymentsMetrics metrics, TimeProvider clock, ILogger<PaymentSettlement> logger)
{
    /// <summary>Returns true when the payment changed.</summary>
    public async Task<bool> ApplyAsync(Payment payment, PspPayment state, PaymentFailureReason? hint, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(state);
        switch (state.Status)
        {
            case PspStatus.Succeeded when payment.Status != PaymentStatus.Succeeded:
                await SucceedAsync(payment, state, ct);
                return true;
            case PspStatus.Failed or PspStatus.Canceled when payment.IsOpen:
                Fail(payment, state.FailureReason ?? hint ?? PaymentFailureReason.Error, retryable: true);
                return true;
            case PspStatus.Pending when hint is { } reason && payment.IsOpen:
                // The reader gave up (declined, cancelled on the reader) but the PaymentIntent stays open: this attempt is over.
                Fail(payment, reason, retryable: true);
                return true;
            default:
                return false;
        }
    }

    /// <summary>Ends an open payment that the PSP did not settle (timeout, cancelled from the POS, order cancelled).</summary>
    public void Fail(Payment payment, PaymentFailureReason reason, bool retryable)
    {
        ArgumentNullException.ThrowIfNull(payment);
        payment.Status = reason == PaymentFailureReason.CancelledAtTerminal ? PaymentStatus.Cancelled : PaymentStatus.Failed;
        payment.FailureReason = reason;
        payment.CompletedAt = clock.GetUtcNow();
        events.Publish(payment.OrderId.ToString(), new PaymentFailed(payment.Id, payment.OrderId, payment.Method, reason, retryable)
        {
            StoreId = payment.StoreId,
            OccurredAt = payment.CompletedAt.Value,
        });
        metrics.Failed(payment, reason);
        LogFailed(logger, payment.Id, payment.OrderId, reason);
    }

    private async Task SucceedAsync(Payment payment, PspPayment state, CancellationToken ct)
    {
        var wasOpen = payment.IsOpen;
        payment.Status = PaymentStatus.Succeeded;
        payment.TipAmount = Cents.ToAmount(state.TipCents);
        payment.AmountCollected = Cents.ToAmount(state.AmountCents - state.TipCents);
        payment.CardBrand = state.CardBrand;
        payment.CardLast4 = state.CardLast4;
        payment.FailureReason = null;
        payment.CompletedAt = clock.GetUtcNow();
        if (payment.AmountCollected != payment.AmountDue)
        {
            LogAmountMismatch(logger, payment.Id, payment.AmountDue, payment.AmountCollected);
        }

        if (!wasOpen)
        {
            LogLateSuccess(logger, payment.Id, payment.OrderId);
        }

        var snapshot = await db.OrderSnapshots.IgnoreQueryFilters().SingleOrDefaultAsync(s => s.OrderId == payment.OrderId, ct);
        if (snapshot is { Status: SnapshotStatus.Open })
        {
            snapshot.Status = SnapshotStatus.Paid;
            snapshot.UpdatedAt = payment.CompletedAt.Value;
        }

        await CompleteAsync(payment, ct);
    }

    /// <summary>
    /// For a payment that just succeeded (card here, cash in <c>CashPaymentEndpoints</c>): publishes <c>PaymentSucceeded</c>
    /// and issues the sale receipt (T26) in the same transaction.
    /// </summary>
    public async Task CompleteAsync(Payment payment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payment);
        await receipts.IssueSaleAsync(payment, ct);
        events.Publish(payment.OrderId.ToString(), new PaymentSucceeded(
            payment.Id, payment.OrderId, payment.Method, payment.AmountDue, payment.AmountCollected, payment.RoundingAdjustment,
            payment.TipAmount, payment.Currency, payment.PspReference, payment.CardBrand, payment.CardLast4, payment.StaffId)
        {
            StoreId = payment.StoreId,
            OccurredAt = payment.CompletedAt!.Value,
        });
        metrics.Succeeded(payment);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Payment {PaymentId} for order {OrderId} failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid paymentId, Guid orderId, PaymentFailureReason reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentId} collected {Collected} for an amount due of {Due}")]
    private static partial void LogAmountMismatch(ILogger logger, Guid paymentId, decimal due, decimal collected);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Payment {PaymentId} for order {OrderId} succeeded at the PSP after it was closed here; recorded as paid")]
    private static partial void LogLateSuccess(ILogger logger, Guid paymentId, Guid orderId);
}

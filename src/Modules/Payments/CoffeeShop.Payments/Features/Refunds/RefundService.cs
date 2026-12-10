using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.Refunds;

/// <summary>
/// Refund steps shared by the endpoint, the automatic refund and the webhook. The caller owns the transaction and saves;
/// <see cref="CalculateAsync"/> needs it open, because it holds the payment's row lock while it checks what is left.
/// </summary>
internal sealed partial class RefundService(
    PaymentsDbContext db, IPaymentProvider provider, IEventPublisher events, ReceiptService receipts, PaymentsMetrics metrics, TimeProvider clock, ILogger<RefundService> logger)
{
    /// <summary>The order's succeeded payment, or null when it is not paid.</summary>
    public Task<Payment?> PaidPaymentAsync(Guid orderId, CancellationToken ct) =>
        db.Payments.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.OrderId == orderId && p.Status == PaymentStatus.Succeeded, ct);

    /// <summary>
    /// Locks the payment (so two refunds never both take what is left) and works out the amounts against the refunds
    /// already made. Pending refunds count: their money is on its way.
    /// </summary>
    public async Task<RefundCalculation> CalculateAsync(
        Payment payment, OrderSnapshot snapshot, IReadOnlyList<RefundLine>? lines, bool refundTip, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(snapshot);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM payments WHERE id = {payment.Id} FOR UPDATE", ct);
        var prior = await db.Refunds.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.PaymentId == payment.Id && r.Status != RefundStatus.Failed).ToListAsync(ct);
        return RefundCalculator.Calculate(
            JsonSerializer.Deserialize<List<OrderLine>>(snapshot.Lines, EventSerialization.Options) ?? [],
            snapshot.TaxRate, snapshot.TaxTotal, new PaidAmounts(payment.AmountCollected, payment.RoundingAdjustment, payment.TipAmount),
            prior.Select(r => new PriorRefund(r.Amount, r.TaxRefunded, r.TipRefunded, LinesOf(r))).ToList(), lines, refundTip);
    }

    public static Refund Create(
        Guid id, Payment payment, PaymentMethod method, RefundAmounts amounts, bool byLine, string reason, DateTimeOffset now) => new()
        {
            Id = id,
            StoreId = payment.StoreId,
            OrderId = payment.OrderId,
            PaymentId = payment.Id,
            Method = method,
            Status = RefundStatus.Pending,
            Amount = amounts.Amount,
            TaxRefunded = amounts.TaxRefunded,
            TipRefunded = amounts.TipRefunded,
            Currency = payment.Currency,
            Lines = JsonSerializer.Serialize(amounts.Lines, EventSerialization.Options),
            ByLine = byLine,
            Reason = reason,
            CreatedAt = now,
        };

    /// <summary>
    /// Sends a card refund to the PSP and applies the answer. The refund row must be added (not yet committed): if the PSP
    /// call throws, the caller rolls back and the same refund id can be sent again (it is the idempotency key).
    /// </summary>
    public async Task SendToPspAsync(Refund refund, Payment payment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(payment);
        var reference = payment.PspReference ?? throw new PspException($"Payment {payment.Id} has no PSP reference.");
        var state = await provider.RefundAsync(new RefundRequest(refund.Id, reference, Cents.From(refund.Total), refund.Currency), ct);
        refund.PspRefundId = state.PspRefundId;
        await ApplyAsync(refund, state, ct);
    }

    /// <summary>Applies the PSP's view of a card refund (the PSP is the source of truth). Returns true when it changed.</summary>
    public async Task<bool> ApplyAsync(Refund refund, PspRefund state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(state);
        refund.PspRefundId ??= state.PspRefundId;
        switch (state.Status)
        {
            case PspRefundStatus.Succeeded when refund.Status != RefundStatus.Succeeded:
                await SucceedAsync(refund, ct);
                return true;
            case PspRefundStatus.Failed when refund.Status != RefundStatus.Failed:
                if (refund.Status == RefundStatus.Succeeded)
                {
                    LogFailedAfterSuccess(logger, refund.Id, refund.OrderId, state.FailureReason);
                }
                else
                {
                    LogFailed(logger, refund.Id, refund.OrderId, state.FailureReason);
                }

                metrics.RefundFailed();
                refund.Status = RefundStatus.Failed;
                refund.FailureMessage = state.FailureReason is { Length: > 200 } long_ ? long_[..200] : state.FailureReason;
                refund.CompletedAt = clock.GetUtcNow();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Pays a cash refund out of a drawer (the caller holds the drawer's lock) and marks it succeeded.</summary>
    public async Task PayOutAsync(Refund refund, DrawerSession drawer, Guid? staffId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(drawer);
        refund.DrawerSessionId = drawer.Id;
        db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            StoreId = refund.StoreId,
            DrawerSessionId = drawer.Id,
            Type = CashMovementType.Refund,
            Amount = -refund.Total,
            OrderId = refund.OrderId,
            PaymentId = refund.PaymentId,
            StaffId = staffId,
            Reason = refund.Reason,
            At = clock.GetUtcNow(),
        });
        await SucceedAsync(refund, ct);
    }

    /// <summary>The id of the automatic refund of a cancelled paid order: the same for every delivery of the event.</summary>
    public static Guid AutomaticRefundId(Guid orderId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"coffeeshop.payments.auto-refund:{orderId:N}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    public static List<RefundLine> LinesOf(Refund refund) =>
        JsonSerializer.Deserialize<List<RefundLine>>(refund.Lines, EventSerialization.Options) ?? [];

    private async Task SucceedAsync(Refund refund, CancellationToken ct)
    {
        refund.Status = RefundStatus.Succeeded;
        refund.FailureMessage = null;
        refund.CompletedAt = clock.GetUtcNow();
        var customer = await db.OrderSnapshots.IgnoreQueryFilters().Where(s => s.OrderId == refund.OrderId)
            .Select(s => s.CustomerId).SingleOrDefaultAsync(ct);
        events.Publish(refund.OrderId.ToString(), new RefundIssued(
            refund.Id, refund.PaymentId, refund.OrderId, customer, refund.Amount, refund.TaxRefunded,
            refund.ByLine ? LinesOf(refund) : null, refund.Reason, refund.Method, refund.IssuedByStaffId ?? Guid.Empty)
        {
            StoreId = refund.StoreId,
            OccurredAt = refund.CompletedAt.Value,
        });
        await receipts.IssueRefundAsync(refund, ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refund {RefundId} for order {OrderId} failed at the PSP: {Reason}")]
    private static partial void LogFailed(ILogger logger, Guid refundId, Guid orderId, string? reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Refund {RefundId} for order {OrderId} failed at the PSP after it succeeded: {Reason}")]
    private static partial void LogFailedAfterSuccess(ILogger logger, Guid refundId, Guid orderId, string? reason);
}

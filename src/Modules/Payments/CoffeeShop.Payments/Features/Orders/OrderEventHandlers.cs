using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.Orders;

/// <summary>Keeps <see cref="OrderSnapshot"/> current from Ordering's events (inbox: once per message).</summary>
internal sealed partial class OrderEventHandlers(
    PaymentsDbContext db, PaymentSettlement settlement, RefundService refunds, IPaymentProvider provider, TimeProvider clock, ILogger<OrderEventHandlers> logger)
    : IEventHandler<OrderCreated>, IEventHandler<OrderCancelled>
{
    public async Task HandleAsync(OrderCreated @event, MessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);
        if (await db.OrderSnapshots.IgnoreQueryFilters().AnyAsync(s => s.OrderId == @event.OrderId, cancellationToken))
        {
            return;
        }

        var store = await db.StoreReplicas.AsNoTracking().SingleOrDefaultAsync(s => s.StoreId == @event.StoreId, cancellationToken);
        var now = clock.GetUtcNow();
        db.OrderSnapshots.Add(new OrderSnapshot
        {
            OrderId = @event.OrderId,
            StoreId = @event.StoreId,
            OrderNumber = @event.OrderNumber,
            BusinessDate = store?.BusinessDate(@event.OccurredAt) ?? DateOnly.FromDateTime(@event.OccurredAt.UtcDateTime),
            Channel = @event.Channel,
            ConsumptionMode = @event.ConsumptionMode,
            CustomerId = @event.CustomerId,
            Lines = JsonSerializer.Serialize(@event.Lines, EventSerialization.Options),
            Subtotal = @event.Subtotal,
            DiscountTotal = @event.DiscountTotal,
            TaxableSubtotal = @event.TaxableSubtotal,
            ExemptSubtotal = @event.ExemptSubtotal,
            TaxRate = @event.TaxRate,
            TaxTotal = @event.TaxTotal,
            Total = @event.Total,
            Currency = @event.Currency,
            Status = SnapshotStatus.Open,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Closes the snapshot and stops a card payment still on the reader. A paid order is refunded in full, tip included
    /// (T25): a card back through the PSP (a PSP error throws, so the message is retried with the same refund id), cash
    /// as a Pending refund that a manager pays out from a drawer on the POS.
    /// </summary>
    public async Task HandleAsync(OrderCancelled @event, MessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var snapshot = await db.OrderSnapshots.IgnoreQueryFilters().SingleOrDefaultAsync(s => s.OrderId == @event.OrderId, cancellationToken);
        if (snapshot is not null && snapshot.Status != SnapshotStatus.Cancelled)
        {
            snapshot.Status = SnapshotStatus.Cancelled;
            snapshot.UpdatedAt = clock.GetUtcNow();
        }

        var open = await db.Payments.IgnoreQueryFilters()
            .Where(p => p.OrderId == @event.OrderId && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Processing))
            .ToListAsync(cancellationToken);
        foreach (var payment in open)
        {
            if (payment.PspReaderId is { } reader)
            {
                try
                {
                    await provider.CancelTerminalActionAsync(reader, cancellationToken);
                }
                catch (PspException ex)
                {
                    LogReaderCancelFailed(logger, ex, payment.Id, ex.Message);
                }
            }

            settlement.Fail(payment, PaymentFailureReason.CancelledAtTerminal, retryable: false);
        }

        if (@event.WasPaid && snapshot is not null)
        {
            await RefundAsync(snapshot, @event.Reason, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task RefundAsync(OrderSnapshot snapshot, OrderCancelReason reason, CancellationToken ct)
    {
        var id = RefundService.AutomaticRefundId(snapshot.OrderId);
        if (await db.Refunds.IgnoreQueryFilters().AnyAsync(r => r.Id == id, ct))
        {
            return;
        }

        if (await refunds.PaidPaymentAsync(snapshot.OrderId, ct) is not { } payment)
        {
            LogNoPayment(logger, snapshot.OrderId);
            return;
        }

        var calculation = await refunds.CalculateAsync(payment, snapshot, null, refundTip: true, ct);
        if (calculation.Amounts is not { } amounts)
        {
            LogNothingToRefund(logger, snapshot.OrderId, calculation.Error);
            return;
        }

        var refund = RefundService.Create(id, payment, payment.Method, amounts, byLine: false, $"Order cancelled ({reason})", clock.GetUtcNow());
        refund.IsAutomatic = true;
        db.Refunds.Add(refund);
        if (payment.Method == PaymentMethod.Card)
        {
            await refunds.SendToPspAsync(refund, payment, ct);
        }

        LogRefunded(logger, snapshot.OrderId, refund.Id, refund.Method, refund.Total);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not stop the reader for payment {PaymentId}: {Reason}")]
    private static partial void LogReaderCancelFailed(ILogger logger, Exception exception, Guid paymentId, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Paid order {OrderId} was cancelled: refund {RefundId} ({Method}, {Total})")]
    private static partial void LogRefunded(ILogger logger, Guid orderId, Guid refundId, PaymentMethod method, decimal total);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Paid order {OrderId} was cancelled but has no succeeded payment here; nothing refunded")]
    private static partial void LogNoPayment(ILogger logger, Guid orderId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Paid order {OrderId} was cancelled; no automatic refund: {Reason}")]
    private static partial void LogNothingToRefund(ILogger logger, Guid orderId, string? reason);
}

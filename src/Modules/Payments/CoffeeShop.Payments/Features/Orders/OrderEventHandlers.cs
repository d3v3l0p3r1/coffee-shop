using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Providers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.Orders;

/// <summary>Keeps <see cref="OrderSnapshot"/> current from Ordering's events (inbox: once per message).</summary>
internal sealed partial class OrderEventHandlers(
    PaymentsDbContext db, PaymentSettlement settlement, IPaymentProvider provider, TimeProvider clock, ILogger<OrderEventHandlers> logger)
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

    /// <summary>Closes the snapshot and stops a card payment still on the reader. A paid order is refunded by T25.</summary>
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

        if (@event.WasPaid)
        {
            LogRefundPending(logger, @event.OrderId);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not stop the reader for payment {PaymentId}: {Reason}")]
    private static partial void LogReaderCancelFailed(ILogger logger, Exception exception, Guid paymentId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Paid order {OrderId} was cancelled; the automatic refund arrives with T25")]
    private static partial void LogRefundPending(ILogger logger, Guid orderId);
}

using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Contracts.Events;
using CoffeeShop.Loyalty.Features.Customers;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Loyalty.Features.Points;

/// <summary>
/// Earning, reversal and redemption from Ordering's and Payments' events (T36), in the inbox transaction (exactly once
/// per message). Points of an order move toward a target, ⌊(net sales − refunded before tax) × rate⌋, so a refund
/// that arrives before the completion (two topics, no order between them) or several refunds end in the same place.
/// </summary>
internal sealed partial class PointsHandlers(
    LoyaltyDbContext db, IEventPublisher events, IOptions<LoyaltyOptions> options, TimeProvider clock, ILogger<PointsHandlers> logger)
    : IEventHandler<OrderCompleted>, IEventHandler<RefundIssued>, IEventHandler<OrderCreated>, IEventHandler<OrderPlaced>, IEventHandler<OrderCancelled>
{
    public async Task HandleAsync(OrderCompleted @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (@event.CustomerId is not { } customerId)
        {
            return; // anonymous order: no points
        }

        var order = await GetOrderAsync(@event.OrderId, @event.StoreId, customerId, cancellationToken);
        if (order.Completed)
        {
            return;
        }

        order.Completed = true;
        order.NetSales = @event.Lines.Sum(l => l.LineTotal); // after discounts, before tax (owner decision 2026-12-12)
        await ReconcileAsync(order, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task HandleAsync(RefundIssued @event, MessageContext context, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FindAsync([@event.OrderId], cancellationToken);
        if (order is null)
        {
            if (@event.CustomerId is not { } customerId)
            {
                return; // anonymous order Loyalty never saw
            }

            order = await GetOrderAsync(@event.OrderId, @event.StoreId, customerId, cancellationToken);
        }

        order.Refunded += @event.Amount - @event.TaxRefunded;
        await ReconcileAsync(order, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The order that uses a reserved reward: attach it, so the reservation no longer expires.</summary>
    public async Task HandleAsync(OrderCreated @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (@event.LoyaltyRedemptionId is not { } redemptionId)
        {
            return;
        }

        if (await db.Redemptions.FindAsync([redemptionId], cancellationToken) is not { } redemption)
        {
            LogUnknownRedemption(logger, redemptionId, @event.OrderId);
            return;
        }

        if (redemption.OrderId is { } attached && attached != @event.OrderId)
        {
            LogRedemptionTaken(logger, redemptionId, @event.OrderId, attached);
            return;
        }

        redemption.OrderId = @event.OrderId;
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The order was paid: confirm its reward, spend the points, <see cref="RewardRedeemed"/>.</summary>
    public async Task HandleAsync(OrderPlaced @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (@event.LoyaltyRedemptionId is not { } redemptionId)
        {
            return;
        }

        if (await db.Redemptions.FindAsync([redemptionId], cancellationToken) is not { } redemption)
        {
            LogUnknownRedemption(logger, redemptionId, @event.OrderId);
            return;
        }

        if (redemption.Status == RedemptionStatus.Confirmed)
        {
            return;
        }

        // A Released one is confirmed too: Ordering gave the discount, so the points are spent even if the hold ran
        // out between the check and the OrderCreated that attaches it. The balance may then go below zero.
        var now = clock.GetUtcNow();
        redemption.Status = RedemptionStatus.Confirmed;
        redemption.ConfirmedAt = now;
        redemption.ReleasedAt = null;
        redemption.OrderId = @event.OrderId;
        var balance = await Ledger.MoveAsync(
            db, redemption.CustomerId, @event.StoreId, -redemption.PointsCost, PointsReason.Redeem, now, @event.OrderId, redemption.Id, cancellationToken);
        events.Publish(redemption.CustomerId.ToString(), new RewardRedeemed(
            redemption.CustomerId, redemption.Id, redemption.RewardId, @event.OrderId, redemption.PointsCost, balance)
        { StoreId = @event.StoreId, OccurredAt = now });
        await TouchAsync(redemption.CustomerId, now, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Releases the order's reward; a confirmed one gives its points back.</summary>
    public async Task HandleAsync(OrderCancelled @event, MessageContext context, CancellationToken cancellationToken)
    {
        var redemption = await db.Redemptions.SingleOrDefaultAsync(
            r => r.OrderId == @event.OrderId && r.Status != RedemptionStatus.Released, cancellationToken);
        if (redemption is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        if (redemption.Status == RedemptionStatus.Confirmed)
        {
            await Ledger.MoveAsync(
                db, redemption.CustomerId, @event.StoreId, redemption.PointsCost, PointsReason.Restore, now, @event.OrderId, redemption.Id, cancellationToken);
        }

        redemption.Status = RedemptionStatus.Released;
        redemption.ReleasedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<LoyaltyOrder> GetOrderAsync(Guid orderId, Guid storeId, Guid customerId, CancellationToken ct)
    {
        if (await db.Orders.FindAsync([orderId], ct) is { } order)
        {
            order.CustomerId ??= customerId;
            return order;
        }

        order = new LoyaltyOrder { OrderId = orderId, StoreId = storeId, CustomerId = customerId };
        db.Orders.Add(order);
        return order;
    }

    /// <summary>Moves the order's points to its target and publishes the change.</summary>
    private async Task ReconcileAsync(LoyaltyOrder order, CancellationToken ct)
    {
        if (order.CustomerId is not { } customerId)
        {
            return;
        }

        var customer = await db.Customers.FindAsync([customerId], ct);
        if (customer is not { Status: CustomerStatus.Active } && order.Points == 0)
        {
            if (customer is null)
            {
                LogUnknownCustomer(logger, order.OrderId);
            }

            return; // unknown or erased: nothing to earn, nothing to take back
        }

        var target = order.Completed ? Ledger.PointsFor(order.NetSales - order.Refunded, options.Value.PointsPerCurrencyUnit) : 0;
        var delta = target - order.Points;
        if (delta == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var reason = delta > 0 ? PointsReason.Earn : PointsReason.Reverse;
        var balance = await Ledger.MoveAsync(db, customerId, order.StoreId, delta, reason, now, order.OrderId, ct: ct);
        order.Points = target;
        var key = customerId.ToString();
        if (delta > 0)
        {
            events.Publish(key, new PointsEarned(customerId, order.OrderId, delta, balance) { StoreId = order.StoreId, OccurredAt = now });
            await TouchAsync(customerId, now, ct);
        }
        else
        {
            events.Publish(key, new PointsReversed(customerId, order.OrderId, -delta, balance) { StoreId = order.StoreId, OccurredAt = now });
        }
    }

    private async Task TouchAsync(Guid customerId, DateTimeOffset now, CancellationToken ct)
    {
        if (await db.Customers.FindAsync([customerId], ct) is { Status: CustomerStatus.Active } customer)
        {
            customer.LastActivityAt = now;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redemption {RedemptionId} of order {OrderId} is unknown")]
    private static partial void LogUnknownRedemption(ILogger logger, Guid redemptionId, Guid orderId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redemption {RedemptionId} for order {OrderId} is already attached to order {AttachedOrderId}")]
    private static partial void LogRedemptionTaken(ILogger logger, Guid redemptionId, Guid orderId, Guid attachedOrderId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Order {OrderId} names a customer Loyalty does not know; no points")]
    private static partial void LogUnknownCustomer(ILogger logger, Guid orderId);
}

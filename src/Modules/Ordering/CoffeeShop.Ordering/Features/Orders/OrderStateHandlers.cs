using CoffeeShop.Barista.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Payments.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>
/// Moves orders on events from Payments and Barista (state table on <see cref="Order"/>). Each handler runs in the
/// inbox transaction; a concurrent change (xmin) throws, and the consumer retries the message.
/// </summary>
internal sealed partial class OrderStateHandlers(
    OrderingDbContext db, IEventPublisher events, OrderNotifications notifications, ILogger<OrderStateHandlers> logger)
    : IEventHandler<PaymentSucceeded>, IEventHandler<OrderInProgress>, IEventHandler<OrderReady>
{
    /// <summary>Records the payment; when the payments cover the total the order is Paid (a paper slip: Completed).</summary>
    public Task HandleAsync(PaymentSucceeded @event, MessageContext context, CancellationToken cancellationToken) =>
        ApplyAsync(@event.OrderId, @event, o => o.RecordPayment(@event.PaymentId, @event.Method, @event.AmountCollected, @event.OccurredAt), @event.OccurredAt, cancellationToken);

    public Task HandleAsync(OrderInProgress @event, MessageContext context, CancellationToken cancellationToken) =>
        ApplyAsync(@event.OrderId, @event, o => o.Start(@event.StartedAt), @event.StartedAt, cancellationToken);

    public Task HandleAsync(OrderReady @event, MessageContext context, CancellationToken cancellationToken) =>
        ApplyAsync(@event.OrderId, @event, o => o.Complete(@event.ReadyAt), @event.ReadyAt, cancellationToken);

    private async Task ApplyAsync(Guid orderId, IntegrationEvent @event, Func<Order, Transition> change, DateTimeOffset at, CancellationToken ct)
    {
        var order = await db.Orders.AsSplitQuery().IgnoreQueryFilters().SingleOrDefaultAsync(o => o.Id == orderId && o.StoreId == @event.StoreId, ct);
        if (order is null)
        {
            LogUnknownOrder(logger, @event.GetType().Name, orderId);
            return;
        }

        var before = order.Status;
        var transition = change(order);
        if (transition == Transition.None)
        {
            LogIgnored(logger, @event.GetType().Name, orderId, before);
            return;
        }

        OrderEvents.For(events, order, transition, at);
        if (order.Status != before)
        {
            notifications.Add(order);
        }

        await db.SaveChangesAsync(ct);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Event} for unknown order {OrderId} ignored")]
    private static partial void LogUnknownOrder(ILogger logger, string @event, Guid orderId);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Event} for order {OrderId} in state {Status} changes nothing")]
    private static partial void LogIgnored(ILogger logger, string @event, Guid orderId, OrderStatus status);
}

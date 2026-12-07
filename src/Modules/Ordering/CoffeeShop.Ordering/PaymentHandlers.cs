using CoffeeShop.Contracts;
using CoffeeShop.Messaging;

namespace CoffeeShop.Ordering;

internal sealed class PaymentCompletedHandler(OrderingDbContext db) : IEventHandler<PaymentCompleted>
{
    public async Task HandleAsync(PaymentCompleted @event, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FindAsync([@event.OrderId], cancellationToken);
        if (order is not { Status: OrderStatus.Placed })
        {
            return; // already handled (at-least-once delivery)
        }

        order.Status = OrderStatus.Paid;
        await db.SaveChangesAsync(cancellationToken);
    }
}

internal sealed class PaymentFailedHandler(OrderingDbContext db) : IEventHandler<PaymentFailed>
{
    public async Task HandleAsync(PaymentFailed @event, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FindAsync([@event.OrderId], cancellationToken);
        if (order is not { Status: OrderStatus.Placed })
        {
            return;
        }

        order.Status = OrderStatus.Cancelled;
        order.CancelReason = @event.Reason;
        await db.SaveChangesAsync(cancellationToken);
    }
}

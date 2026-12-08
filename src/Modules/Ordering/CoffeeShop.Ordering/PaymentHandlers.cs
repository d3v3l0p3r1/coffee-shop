using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;

namespace CoffeeShop.Ordering;

/// <summary>
/// The order is paid: mark it Paid and tell the barista (<see cref="OrderPlaced"/>). A declined card leaves the
/// order Pending (decision 3), so <c>PaymentFailed</c> needs no handler here.
/// </summary>
internal sealed class PaymentSucceededHandler(OrderingDbContext db, IEventPublisher events) : IEventHandler<PaymentSucceeded>
{
    public async Task HandleAsync(PaymentSucceeded @event, MessageContext context, CancellationToken cancellationToken)
    {
        var order = await db.Orders.FindAsync([@event.OrderId], cancellationToken);
        if (order is not { Status: OrderStatus.Placed })
        {
            return; // already handled (at-least-once delivery)
        }

        order.Status = OrderStatus.Paid;
        await db.SaveChangesAsync(cancellationToken);
        // TODO(T09): publish through the outbox in the same transaction.
        await events.PublishAsync(order.Id.ToString(), new OrderPlaced(
            order.Id, order.Number, OrderChannel.Counter, ConsumptionMode.ToGo, TicketLabel: null, order.ToLines(),
            PaidAt: @event.OccurredAt, LoyaltyRedemptionId: null, PickupAt: null)
        { StoreId = order.StoreId }, cancellationToken);
    }
}

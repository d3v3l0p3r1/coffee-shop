using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>Publishes the order events for a state change (into the outbox, so they commit with the order).</summary>
internal static class OrderEvents
{
    public static void Created(IEventPublisher events, Order o) =>
        events.Publish(o.Id.ToString(), new OrderCreated(
            o.Id, o.OrderNumber, o.Channel, o.ConsumptionMode, o.CustomerId, o.ContractLines(),
            o.Subtotal, o.DiscountTotal, o.TaxableSubtotal, o.ExemptSubtotal, o.TaxRate, o.TaxTotal, o.Total, o.Currency,
            o.CreatedByStaffId, LoyaltyRedemptionId: null)
        { StoreId = o.StoreId, OccurredAt = o.CreatedAt });

    /// <summary>Publishes what <paramref name="transition"/> means: OrderPlaced, OrderCompleted or OrderCancelled.</summary>
    public static void For(IEventPublisher events, Order o, Transition transition, DateTimeOffset at)
    {
        var key = o.Id.ToString();
        switch (transition)
        {
            case Transition.Paid:
                events.Publish(key, new OrderPlaced(
                    o.Id, o.OrderNumber, o.Channel, o.ConsumptionMode, o.TicketLabel, o.ContractLines(), o.PaidAt ?? at,
                    LoyaltyRedemptionId: null, PickupAt: null, o.CustomerId)
                { StoreId = o.StoreId, OccurredAt = at });
                break;
            case Transition.Completed:
                events.Publish(key, new OrderCompleted(o.Id, o.Channel, o.CustomerId, o.ContractLines(), o.Total, o.Currency, o.CompletedAt ?? at)
                { StoreId = o.StoreId, OccurredAt = at });
                break;
            case Transition.Cancelled:
                events.Publish(key, new OrderCancelled(o.Id, o.CancelReason ?? OrderCancelReason.CancelledByStaff, o.WasPaid)
                { StoreId = o.StoreId, OccurredAt = at });
                break;
            case Transition.PaidAfterCancel:
                events.Publish(key, new OrderCancelled(o.Id, OrderCancelReason.PaymentAfterCancel, WasPaid: true)
                { StoreId = o.StoreId, OccurredAt = at });
                break;
            case Transition.None:
            case Transition.PartlyPaid:
            case Transition.Started:
            default:
                break;
        }
    }
}

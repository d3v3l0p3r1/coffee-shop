using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Barista.Contracts.Events;

/// <summary>Topics owned by the Barista module.</summary>
public static class BaristaTopics
{
    /// <summary>Ticket events, key = orderId, 2 partitions.</summary>
    public const string TicketEvents = "barista.ticket-events.v1";
}

/// <summary>A barista started the order. Key = orderId.</summary>
[EventType("coffeeshop.barista.OrderInProgress.v1", Topic = BaristaTopics.TicketEvents)]
public sealed record OrderInProgress(Guid TicketId, Guid OrderId, Guid? StartedByStaffId, DateTimeOffset StartedAt) : IntegrationEvent;

/// <summary>The order is ready for pickup (the order is then Completed). Key = orderId.</summary>
[EventType("coffeeshop.barista.OrderReady.v1", Topic = BaristaTopics.TicketEvents)]
public sealed record OrderReady(
    Guid TicketId, Guid OrderId, int OrderNumber, OrderChannel Channel, Guid? CustomerId, DateTimeOffset ReadyAt) : IntegrationEvent;

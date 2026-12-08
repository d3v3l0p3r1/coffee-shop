using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Barista.Features.Tickets;

/// <summary>
/// Creates and cancels tickets from Ordering's events, in the inbox transaction (exactly once per message). Both events
/// of an order share its key, so they arrive in order on one partition; the marker row covers a cancel that was
/// produced before the order was placed (or a replay in another order).
/// </summary>
internal sealed partial class TicketHandlers(
    BaristaDbContext db, TicketNotifications notifications, TimeProvider clock, ILogger<TicketHandlers> logger)
    : IEventHandler<OrderPlaced>, IEventHandler<OrderCancelled>
{
    public async Task HandleAsync(OrderPlaced @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (await FindAsync(@event.OrderId, cancellationToken) is { } existing)
        {
            LogPlacedIgnored(logger, @event.OrderId, existing.Status);
            return;
        }

        var ticket = Ticket.Place(@event, clock.GetUtcNow());
        db.Tickets.Add(ticket);
        notifications.Add(ticket, KdsHub.TicketCreated);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task HandleAsync(OrderCancelled @event, MessageContext context, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (await FindAsync(@event.OrderId, cancellationToken) is not { } ticket)
        {
            db.Tickets.Add(Ticket.Marker(@event.StoreId, @event.OrderId, now));
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        if (!ticket.Cancel(now))
        {
            LogCancelIgnored(logger, @event.OrderId, ticket.Status);
            return;
        }

        notifications.Add(ticket, KdsHub.TicketCancelled);
        await db.SaveChangesAsync(cancellationToken);
    }

    private Task<Ticket?> FindAsync(Guid orderId, CancellationToken ct) =>
        db.Tickets.IgnoreQueryFilters().SingleOrDefaultAsync(t => t.OrderId == orderId, ct);

    [LoggerMessage(Level = LogLevel.Information, Message = "OrderPlaced for order {OrderId} ignored: ticket already {Status}")]
    private static partial void LogPlacedIgnored(ILogger logger, Guid orderId, TicketStatus status);

    [LoggerMessage(Level = LogLevel.Information, Message = "OrderCancelled for order {OrderId} changes nothing: ticket is {Status}")]
    private static partial void LogCancelIgnored(ILogger logger, Guid orderId, TicketStatus status);
}

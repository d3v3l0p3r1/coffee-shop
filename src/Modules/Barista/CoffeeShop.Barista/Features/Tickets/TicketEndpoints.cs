using CoffeeShop.Barista.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Barista.Features.Tickets;

/// <summary>Ticket API under <c>/api/barista/tickets</c> (T19), policy <c>Kitchen</c> (Barista, Manager, Owner, KdsDevice).</summary>
internal static class TicketEndpoints
{
    public const string Path = $"/api/{BaristaModule.Name}/tickets";

    private const string Active = "active";
    private const string Recent = "recent";

    public static void MapTickets(this IEndpointRouteBuilder app)
    {
        var tickets = app.MapGroup(Path).WithTags(BaristaModule.Name).RequireAuthorization(CoffeeShopPolicies.Kitchen);
        tickets.MapGet("/", List);
        tickets.MapPost("/{id:guid}/start", Start);
        tickets.MapPost("/{id:guid}/ready", Ready);
        tickets.MapPost("/{id:guid}/undo", Undo);
        tickets.MapPost("/{id:guid}/recall", Recall);
    }

    /// <summary>
    /// <c>status=active</c> (default), the display's list: New and InProgress, Ready from the last <see cref="BaristaOptions.ReadyToDone"/>, and
    /// Cancelled from the last <see cref="BaristaOptions.CancelledVisible"/> (struck through), oldest first.
    /// <c>status=recent</c>, the recall list: Ready and Done tickets made ready within <see cref="BaristaOptions.RecallWindow"/>,
    /// newest first (at most 50).
    /// </summary>
    private static async Task<IResult> List(
        string? status, string? station, BaristaDbContext db, IOptions<BaristaOptions> options, TimeProvider clock, CancellationToken ct)
    {
        if (status is not (null or Active or Recent))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["status"] = ["status must be active or recent."] });
        }

        string? stationName = null;
        if (station is not null)
        {
            if (!Enum.TryParse<Station>(station, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["station"] = [$"Unknown station '{station}'."] });
            }

            stationName = parsed.ToString();
        }

        var now = clock.GetUtcNow();
        if (status == Recent)
        {
            // The recall dialog: what was made recently, newest first, so a barista can bring a ticket back.
            var recallSince = now - options.Value.RecallWindow;
            var recentQuery = db.Tickets.AsNoTracking().Where(t => t.Placed
                && (t.Status == TicketStatus.Ready || t.Status == TicketStatus.Done) && t.ReadyAt > recallSince);
            if (stationName is not null)
            {
                recentQuery = recentQuery.Where(t => t.Stations.Contains(stationName));
            }

            var recent = await recentQuery.OrderByDescending(t => t.ReadyAt).ThenByDescending(t => t.Id).Take(50).ToListAsync(ct);
            return TypedResults.Ok(recent.Select(TicketDto.From).ToList());
        }

        var readySince = now - options.Value.ReadyToDone;
        var cancelledSince = now - options.Value.CancelledVisible;
        var query = db.Tickets.AsNoTracking().Where(t => t.Placed && (
            t.Status == TicketStatus.New
            || t.Status == TicketStatus.InProgress
            || (t.Status == TicketStatus.Ready && t.LastActionAt > readySince)
            || (t.Status == TicketStatus.Cancelled && t.CancelledAt > cancelledSince)));
        if (stationName is not null)
        {
            query = query.Where(t => t.Stations.Contains(stationName));
        }

        var tickets = await query.OrderBy(t => t.ReceivedAt).ThenBy(t => t.Id).ToListAsync(ct);
        return TypedResults.Ok(tickets.Select(TicketDto.From).ToList());
    }

    /// <summary>New → InProgress and <see cref="OrderInProgress"/>; a repeat answers 200 without a new event.</summary>
    private static Task<IResult> Start(Guid id, TicketDesk desk, CancellationToken ct) =>
        desk.ActAsync(id, (ticket, now, staffId, events) =>
        {
            if (!ticket.Start(staffId, now))
            {
                return false;
            }

            events.Publish(ticket.OrderId.ToString(), new OrderInProgress(ticket.Id, ticket.OrderId, staffId, now)
            { StoreId = ticket.StoreId, OccurredAt = now });
            return true;
        }, m => m.Started, ct);

    /// <summary>New or InProgress → Ready and <see cref="OrderReady"/>; a repeat answers 200 without a new event.</summary>
    private static Task<IResult> Ready(Guid id, TicketDesk desk, CancellationToken ct) =>
        desk.ActAsync(id, (ticket, now, staffId, events) =>
        {
            if (!ticket.MarkReady(staffId, now))
            {
                return false;
            }

            events.Publish(ticket.OrderId.ToString(), new OrderReady(ticket.Id, ticket.OrderId, ticket.OrderNumber, ticket.Channel, ticket.CustomerId, now)
            { StoreId = ticket.StoreId, OccurredAt = now });
            return true;
        }, m => m.Ready, ct);

    private static Task<IResult> Recall(Guid id, TicketDesk desk, CancellationToken ct) =>
        desk.ActAsync(id, (ticket, now, _, _) => ticket.Recall(now), record: null, ct);

    /// <summary>
    /// Reverts the last start or ready within <see cref="BaristaOptions.UndoWindow"/>, only while its event still waits
    /// in the outbox: the row is deleted in the same transaction. The relay locks the rows it sends (<c>FOR UPDATE</c>),
    /// so the delete either wins or finds the row sent. Otherwise 409 and the barista uses <c>recall</c>.
    /// </summary>
    private static async Task<IResult> Undo(
        Guid id, BaristaDbContext db, TicketNotifications notifications, IOptions<BaristaOptions> options, TimeProvider clock, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Tickets.FromSql($"SELECT *, xmin FROM tickets WHERE id = {id} AND placed FOR UPDATE").SingleOrDefaultAsync(ct) is not { } ticket)
        {
            return TypedResults.NotFound();
        }

        var now = clock.GetUtcNow();
        var eventType = ticket.LastAction switch
        {
            TicketAction.Start => EventTypeRegistry.Describe(typeof(OrderInProgress)).Type,
            TicketAction.Ready => EventTypeRegistry.Describe(typeof(OrderReady)).Type,
            _ => null,
        };
        if (eventType is null || now - ticket.LastActionAt > options.Value.UndoWindow)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Nothing to undo",
                detail: "The last action is older than the undo window or was already undone. Use recall.");
        }

        var key = ticket.OrderId.ToString();
        var deleted = await db.Set<OutboxMessage>()
            .Where(m => m.MessageKey == key && m.Type == eventType && m.SentAt == null)
            .ExecuteDeleteAsync(ct);
        if (deleted == 0)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, title: "Already sent",
                detail: "The event of the last action has already been sent. Use recall.");
        }

        ticket.Undo(now);
        notifications.Add(ticket, KdsHub.TicketUpdated);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok(TicketDto.From(ticket));
    }
}

/// <summary>Runs one ticket action: load, change, publish, save; retried on a concurrent change (a double tap).</summary>
internal sealed class TicketDesk(
    BaristaDbContext db, IEventPublisher events, TicketNotifications notifications, BaristaMetrics metrics, ICurrentUser user, TimeProvider clock)
{
    private const int MaxAttempts = 3;

    /// <summary>Changes the ticket and publishes its event; false when nothing changes.</summary>
    public delegate bool Change(Ticket ticket, DateTimeOffset now, Guid? staffId, IEventPublisher events);

    public async Task<IResult> ActAsync(Guid id, Change change, Func<BaristaMetrics, Action<Ticket>>? record, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            db.ChangeTracker.Clear();
            if (await db.Tickets.SingleOrDefaultAsync(t => t.Id == id && t.Placed, ct) is not { } ticket)
            {
                return TypedResults.NotFound();
            }

            var now = clock.GetUtcNow();
            if (!change(ticket, now, user.StaffId, events))
            {
                return TypedResults.Ok(TicketDto.From(ticket)); // idempotent: nothing changes, no event
            }

            notifications.Add(ticket, KdsHub.TicketUpdated);
            try
            {
                await db.SaveChangesAsync(ct);
                record?.Invoke(metrics)(ticket);
                return TypedResults.Ok(TicketDto.From(ticket));
            }
            catch (DbUpdateConcurrencyException) when (attempt < MaxAttempts)
            {
                notifications.Discard(); // the other request won; look again (usually: nothing left to do)
            }
        }
    }
}

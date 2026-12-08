using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Persistence;

namespace CoffeeShop.Barista.Features.Tickets;

internal enum TicketStatus
{
    New,
    InProgress,
    Ready,
    Done,
    Cancelled,
}

/// <summary>The last barista action, for <c>undo</c>.</summary>
internal enum TicketAction
{
    None,
    Start,
    Ready,
}

/// <summary>A line as the barista sees it (from <see cref="OrderLine"/>, without prices).</summary>
internal sealed record TicketLine(
    Guid LineId, string Name, string SizeCode, int Quantity, IReadOnlyList<string> Modifiers, string? Notes, Station Station, Guid? ComboId)
{
    /// <summary>The priced line of a combo: a heading for its component lines, not something to make.</summary>
    public bool IsComboHeading => ComboId == LineId;

    public static TicketLine From(OrderLine line) => new(
        line.LineId, line.Name, line.SizeCode, line.Quantity,
        [.. line.Modifiers.Select(m => m.Quantity > 1 ? $"{m.Name} ×{m.Quantity}" : m.Name)],
        line.Notes, line.Station, line.ComboId);
}

/// <summary>
/// A KDS ticket for a paid order (T19). Short-lived: shown while New, InProgress and Ready, Done after 2 min, deleted
/// after 7 days. A ticket that is Cancelled without lines is a marker for a cancel that arrived before <c>OrderPlaced</c>.
/// </summary>
internal sealed class Ticket : IStoreScoped, IAggregateRoot
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public Guid OrderId { get; set; }
    public int OrderNumber { get; set; }
    public string? TicketLabel { get; set; }
    public Guid? CustomerId { get; set; }

    /// <summary>False for a marker: the cancel arrived before <c>OrderPlaced</c>, there is nothing to show.</summary>
    public bool Placed { get; set; }

    public OrderChannel Channel { get; set; }
    public ConsumptionMode ConsumptionMode { get; set; }
    public TicketStatus Status { get; set; }

    /// <summary><see cref="TicketLine"/>[] as JSON.</summary>
    public string Lines { get; set; } = "[]";

    /// <summary>Distinct stations of the lines to make (combo headings excluded).</summary>
    public string[] Stations { get; set; } = [];

    public DateTimeOffset ReceivedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public DateTimeOffset? DoneAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public Guid? StartedByStaffId { get; set; }
    public Guid? ReadyByStaffId { get; set; }

    /// <summary>When a barista last acted (start, ready, recall): the Ready → Done timer and the undo window count from it.</summary>
    public DateTimeOffset LastActionAt { get; set; }

    public TicketAction LastAction { get; set; }

    public static Ticket Place(OrderPlaced e, DateTimeOffset at)
    {
        var ticket = new Ticket
        {
            StoreId = e.StoreId,
            OrderId = e.OrderId,
            OrderNumber = e.OrderNumber,
            TicketLabel = e.TicketLabel,
            CustomerId = e.CustomerId,
            Placed = true,
            Channel = e.Channel,
            ConsumptionMode = e.ConsumptionMode,
            Status = TicketStatus.New,
            ReceivedAt = at,
            LastActionAt = at,
        };
        ticket.SetLines(e.Lines.Select(TicketLine.From));
        return ticket;
    }

    /// <summary>A cancel for an order Barista has not seen yet: a marker, so a late <c>OrderPlaced</c> is ignored.</summary>
    public static Ticket Marker(Guid storeId, Guid orderId, DateTimeOffset at) => new()
    {
        StoreId = storeId,
        OrderId = orderId,
        Status = TicketStatus.Cancelled,
        ReceivedAt = at,
        CancelledAt = at,
        LastActionAt = at,
    };

    public IReadOnlyList<TicketLine> LineList => JsonSerializer.Deserialize<List<TicketLine>>(Lines, EventSerialization.Options) ?? [];

    public void SetLines(IEnumerable<TicketLine> lines)
    {
        var list = lines.ToList();
        Lines = JsonSerializer.Serialize(list, EventSerialization.Options);
        Stations = [.. list.Where(l => !l.IsComboHeading).Select(l => l.Station.ToString()).Distinct().Order(StringComparer.Ordinal)];
    }

    /// <summary>New → InProgress. False when nothing changes (already started, or further).</summary>
    public bool Start(Guid? staffId, DateTimeOffset at)
    {
        if (Status != TicketStatus.New)
        {
            return false;
        }

        Status = TicketStatus.InProgress;
        StartedAt = at;
        StartedByStaffId = staffId;
        Remember(TicketAction.Start, at);
        return true;
    }

    /// <summary>New or InProgress → Ready.</summary>
    public bool MarkReady(Guid? staffId, DateTimeOffset at)
    {
        if (Status is not (TicketStatus.New or TicketStatus.InProgress))
        {
            return false;
        }

        Status = TicketStatus.Ready;
        ReadyAt = at;
        ReadyByStaffId = staffId;
        Remember(TicketAction.Ready, at);
        return true;
    }

    /// <summary>Reverts the last start or ready (the caller has removed its unsent event).</summary>
    public void Undo(DateTimeOffset at)
    {
        switch (LastAction)
        {
            case TicketAction.Start:
                Status = TicketStatus.New;
                StartedAt = null;
                StartedByStaffId = null;
                break;
            case TicketAction.Ready:
                Status = StartedAt is null ? TicketStatus.New : TicketStatus.InProgress;
                ReadyAt = null;
                ReadyByStaffId = null;
                break;
            case TicketAction.None:
            default:
                return;
        }

        LastAction = TicketAction.None;
        LastActionAt = at;
    }

    /// <summary>Ready or Done → Ready again for another 2 min (a customer asks where their drink is).</summary>
    public bool Recall(DateTimeOffset at)
    {
        if (Status is not (TicketStatus.Ready or TicketStatus.Done))
        {
            return false;
        }

        Status = TicketStatus.Ready;
        DoneAt = null;
        LastActionAt = at;
        LastAction = TicketAction.None;
        return true;
    }

    /// <summary>Ready → Done: the ticket leaves the display.</summary>
    public bool MarkDone(DateTimeOffset at)
    {
        if (Status != TicketStatus.Ready)
        {
            return false;
        }

        Status = TicketStatus.Done;
        DoneAt = at;
        LastAction = TicketAction.None;
        return true;
    }

    /// <summary>Any state but Done → Cancelled.</summary>
    public bool Cancel(DateTimeOffset at)
    {
        if (Status is TicketStatus.Done or TicketStatus.Cancelled)
        {
            return false;
        }

        Status = TicketStatus.Cancelled;
        CancelledAt = at;
        LastActionAt = at;
        return true;
    }

    private void Remember(TicketAction action, DateTimeOffset at)
    {
        LastAction = action;
        LastActionAt = at;
    }
}

/// <summary>The ticket as the KDS shows it.</summary>
internal sealed record TicketDto(
    Guid Id,
    Guid OrderId,
    int OrderNumber,
    string? TicketLabel,
    OrderChannel Channel,
    ConsumptionMode ConsumptionMode,
    TicketStatus Status,
    IReadOnlyList<TicketLine> Lines,
    IReadOnlyList<string> Stations,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? CancelledAt)
{
    public static TicketDto From(Ticket t) => new(
        t.Id, t.OrderId, t.OrderNumber, t.TicketLabel, t.Channel, t.ConsumptionMode, t.Status, t.LineList, t.Stations,
        t.ReceivedAt, t.StartedAt, t.ReadyAt, t.CancelledAt);
}

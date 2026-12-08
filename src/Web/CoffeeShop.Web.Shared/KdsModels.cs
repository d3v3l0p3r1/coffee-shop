using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Web.Shared;

// Shapes of /api/barista/tickets and the /hubs/kds messages (T19): camelCase, enums as strings.

/// <summary>Ticket status as the barista display knows it.</summary>
public enum TicketStatus
{
    New,
    InProgress,
    Ready,
    Done,
    Cancelled,
}

/// <summary>A line to make: no prices; modifiers already as text (<c>Oat milk</c>, <c>Extra shot ×2</c>).</summary>
public sealed record KdsTicketLine(
    Guid LineId, string Name, string SizeCode, int Quantity, IReadOnlyList<string> Modifiers, string? Notes, Station Station, Guid? ComboId)
{
    /// <summary>The priced line of a combo: a heading for the component lines below it.</summary>
    public bool IsComboHeading => ComboId == LineId;
}

/// <summary>A ticket on the barista display.</summary>
public sealed record KdsTicket(
    Guid Id,
    Guid OrderId,
    int OrderNumber,
    string? TicketLabel,
    OrderChannel Channel,
    ConsumptionMode ConsumptionMode,
    TicketStatus Status,
    IReadOnlyList<KdsTicketLine> Lines,
    IReadOnlyList<string> Stations,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? ReadyAt,
    DateTimeOffset? CancelledAt);

/// <summary>A ticket list and the server's clock when it was read (the <c>Date</c> header), for the age timers.</summary>
public sealed record KdsTicketList(IReadOnlyList<KdsTicket> Tickets, DateTimeOffset? ServerTime);

using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.DayClose;

internal enum DayCloseStatus
{
    /// <summary>The Z report of the day; at most one per store and business date.</summary>
    Closed,

    /// <summary>Reopened by an owner: kept as history, a new close makes the next version.</summary>
    Superseded,
}

/// <summary>
/// A closed business day (T27): the Z report as it was at close (<see cref="Document"/>, jsonb, never changed). An owner
/// can reopen it, which marks this version <see cref="DayCloseStatus.Superseded"/>; the next close is version + 1.
/// </summary>
[Audited]
internal sealed class DayClose : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public DateOnly BusinessDate { get; set; }
    public int Version { get; set; }
    public DayCloseStatus Status { get; set; }

    /// <summary>The <see cref="ZReport"/> (jsonb).</summary>
    public string Document { get; set; } = "{}";

    public DateTimeOffset ClosedAt { get; set; }
    /// <summary>The staff member (POS PIN) or the Entra user (back office) who closed the day.</summary>
    public Guid? ClosedBy { get; set; }
    public DateTimeOffset? ReopenedAt { get; set; }
    public Guid? ReopenedBy { get; set; }
    public string? ReopenReason { get; set; }
}

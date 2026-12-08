namespace CoffeeShop.Barista;

/// <summary>Barista settings (section <c>Barista</c>).</summary>
internal sealed class BaristaOptions
{
    public const string SectionName = "Barista";

    /// <summary>A Ready ticket becomes Done (leaves the display) after this. Default 2 min.</summary>
    public TimeSpan ReadyToDone { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Window for <c>undo</c> after an action. Default 10 s.</summary>
    public TimeSpan UndoWindow { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>A cancelled ticket stays in the active list (struck through) for this long. Default 30 s.</summary>
    public TimeSpan CancelledVisible { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>The recall list (<c>status=recent</c>) shows tickets made ready in this window. Default 30 min.</summary>
    public TimeSpan RecallWindow { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Tickets are deleted after this. Default 7 days.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);

    /// <summary>How often the housekeeping job runs (Ready → Done, purge). Default 15 s.</summary>
    public TimeSpan HousekeepingInterval { get; set; } = TimeSpan.FromSeconds(15);
}

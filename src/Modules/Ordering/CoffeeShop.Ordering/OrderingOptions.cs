namespace CoffeeShop.Ordering;

/// <summary>Ordering settings (section <c>Ordering</c>).</summary>
internal sealed class OrderingOptions
{
    public const string SectionName = "Ordering";

    /// <summary>Pending orders without payment are cancelled after this (reason <c>PaymentTimeout</c>). Default 15 min.</summary>
    public TimeSpan PendingTimeout { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>How often the sweeper looks for timed-out orders and expired ticket labels. Default 1 min.</summary>
    public TimeSpan SweepInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary><c>ticket_label</c> (a customer's name on the cup) is erased after this. Default 2 days.</summary>
    public TimeSpan TicketLabelRetention { get; set; } = TimeSpan.FromDays(2);

    /// <summary>How far back a paper-slip order (<c>recordedAt</c>) may be entered. Default 72 h.</summary>
    public TimeSpan PaperSlipWindow { get; set; } = TimeSpan.FromHours(72);

    /// <summary>
    /// Read <c>catalog.menu-snapshot.v1</c> from the beginning when the replicas are empty, before serving orders.
    /// Default on. Module tests without Kafka turn it off.
    /// </summary>
    public bool BootstrapFromSnapshot { get; set; } = true;
}

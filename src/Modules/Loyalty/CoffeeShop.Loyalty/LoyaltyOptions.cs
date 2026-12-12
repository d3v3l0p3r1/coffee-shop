namespace CoffeeShop.Loyalty;

/// <summary>Loyalty settings (section <c>Modules:Loyalty</c>). Owner decisions of 2026-12-12 as defaults (T36).</summary>
internal sealed class LoyaltyOptions
{
    public const string SectionName = "Modules:Loyalty";

    /// <summary>Points per whole dollar of net sales (line totals after discounts, before tax), rounded down. Default 1.</summary>
    public int PointsPerCurrencyUnit { get; set; } = 1;

    /// <summary>How long a redeemed reward is held before an order uses it. Default 15 minutes.</summary>
    public TimeSpan ReservationTime { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>A customer's personal data is erased after this long without activity. Default 24 months (730 days).</summary>
    public TimeSpan InactivityErasure { get; set; } = TimeSpan.FromDays(730);

    /// <summary>Guest contact details of an online order are deleted after this. Default 30 days.</summary>
    public TimeSpan GuestContactRetention { get; set; } = TimeSpan.FromDays(30);

    /// <summary>How often housekeeping runs (expired reservations, inactivity erasure, guest contacts). Default 1 minute.</summary>
    public TimeSpan HousekeepingInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Terms version a new profile must accept. Change it when the terms change.</summary>
    public string TermsVersion { get; set; } = "2026-12";
}

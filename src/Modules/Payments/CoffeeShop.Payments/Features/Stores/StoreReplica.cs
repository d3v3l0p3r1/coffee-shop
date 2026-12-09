namespace CoffeeShop.Payments.Features.Stores;

/// <summary>
/// The store's settings from <c>StoreSettingsChanged</c> (time zone and business day for snapshots; cash rules,
/// certificate of authority and receipt footer for T24 and T26). Newer versions win.
/// </summary>
internal sealed class StoreReplica
{
    public Guid StoreId { get; set; }
    public long Version { get; set; }
    public string TimeZone { get; set; } = "UTC";
    public TimeOnly BusinessDayStartsAt { get; set; }

    /// <summary>Cash is rounded down to this (T24).</summary>
    public decimal CashRoundingIncrement { get; set; } = 0.05m;

    /// <summary>Bills above this may be refused (the POS warns).</summary>
    public decimal CashMaxBill { get; set; } = 100.00m;

    /// <summary>The whole event (jsonb).</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>The business date of <paramref name="at"/> in this store.</summary>
    public DateOnly BusinessDate(DateTimeOffset at) => BusinessDateOf(at, TimeZone, BusinessDayStartsAt);

    public static DateOnly BusinessDateOf(DateTimeOffset at, string timeZone, TimeOnly dayStartsAt)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found) ? found : TimeZoneInfo.Utc;
        var local = TimeZoneInfo.ConvertTime(at, zone).DateTime - dayStartsAt.ToTimeSpan();
        return DateOnly.FromDateTime(local);
    }
}

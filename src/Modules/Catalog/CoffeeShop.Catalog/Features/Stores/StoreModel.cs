using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;

namespace CoffeeShop.Catalog.Features.Stores;

/// <summary>
/// A shop with its settings as data (T17): time zone, currency, tax rates with effective dates, the tax rule matrix,
/// cash rules and receipt texts. Every change raises <see cref="Version"/> and publishes <c>StoreSettingsChanged</c>.
/// Not store-scoped: the id is the store; owners and admins manage any store.
/// </summary>
[Audited]
internal sealed class Store : IAuditable, IAggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string? AddressLine1 { get; set; }
    public string? City { get; set; }
    public string? State { get; set; }
    public string? PostalCode { get; set; }

    /// <summary>Short store code for receipt numbers (T26), e.g. <c>MAN1</c>: 2–8 capital letters or digits.</summary>
    public string? Code { get; set; }

    /// <summary>Phone printed on receipts (T26).</summary>
    public string? Phone { get; set; }

    /// <summary>IANA id, e.g. <c>America/New_York</c>.</summary>
    public required string TimeZone { get; set; }

    /// <summary>ISO 4217, e.g. <c>USD</c>.</summary>
    public required string Currency { get; set; }

    /// <summary>E.g. <c>NY-NYC</c>.</summary>
    public required string TaxJurisdiction { get; set; }

    public string? CertificateOfAuthority { get; set; }
    public string? ReceiptFooter { get; set; }
    public decimal CashMaxBill { get; set; }
    public decimal CashRoundingIncrement { get; set; }

    /// <summary>Local time the business day starts; orders before it belong to the previous day.</summary>
    public TimeOnly BusinessDayStartsAt { get; set; }

    /// <summary>JSON array of <see cref="OpeningHours"/> (jsonb), or <see langword="null"/>.</summary>
    public string? OpeningHours { get; set; }

    public bool IsActive { get; set; } = true;

    [AuditIgnore]
    public long Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public List<StoreTaxRate> TaxRates { get; set; } = [];
    public List<StoreTaxRule> TaxRules { get; set; } = [];

    /// <summary>The business date of <paramref name="now"/> in the store's time zone.</summary>
    public DateOnly BusinessDate(DateTimeOffset now)
    {
        var local = TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(TimeZone));
        return DateOnly.FromDateTime(local.DateTime.Add(-BusinessDayStartsAt.ToTimeSpan()));
    }

    /// <summary>The rate effective on <paramref name="date"/>, or <see langword="null"/> before the first one.</summary>
    public StoreTaxRate? RateOn(DateOnly date) =>
        TaxRates.Where(r => r.EffectiveFrom <= date).MaxBy(r => r.EffectiveFrom);
}

/// <summary>A sales tax rate from a business date on. Rates effective today or earlier are immutable.</summary>
[Audited]
internal sealed class StoreTaxRate
{
    public Guid StoreId { get; set; }
    public decimal Rate { get; set; }
    public DateOnly EffectiveFrom { get; set; }
}

/// <summary>One cell of the tax rule matrix: is a tax category taxable for a consumption mode.</summary>
[Audited]
internal sealed class StoreTaxRule
{
    public Guid StoreId { get; set; }
    public TaxCategory TaxCategory { get; set; }
    public ConsumptionMode ConsumptionMode { get; set; }
    public bool Taxable { get; set; }
}

/// <summary>Opening hours of one weekday, local time.</summary>
internal sealed record OpeningHours(DayOfWeek Day, TimeOnly Opens, TimeOnly Closes);

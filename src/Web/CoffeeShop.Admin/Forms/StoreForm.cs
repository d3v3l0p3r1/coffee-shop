using CoffeeShop.Admin.Api;

namespace CoffeeShop.Admin.Forms;

public sealed class DayHours
{
    public DayOfWeek Day { get; init; }

    public bool IsOpen { get; set; }

    public TimeSpan? Opens { get; set; } = new(7, 0, 0);

    public TimeSpan? Closes { get; set; } = new(19, 0, 0);
}

/// <summary>The store settings form; opening hours as one row per weekday (closed days are left out of the request).</summary>
public sealed class StoreForm
{
    private Store _store = null!;

    public string Name { get; set; } = "";

    public string? AddressLine1 { get; set; }

    public string? City { get; set; }

    public string? State { get; set; }

    public string? PostalCode { get; set; }

    public string? Code { get; set; }

    public string? Phone { get; set; }

    public string TimeZone { get; set; } = "";

    public string TaxJurisdiction { get; set; } = "";

    public string? CertificateOfAuthority { get; set; }

    public string? ReceiptFooter { get; set; }

    public decimal CashMaxBill { get; set; }

    public decimal CashRoundingIncrement { get; set; }

    public List<DayHours> Hours { get; set; } = [];

    public static StoreForm From(Store store)
    {
        ArgumentNullException.ThrowIfNull(store);
        DayOfWeek[] week = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
        return new()
        {
            _store = store,
            Name = store.Name,
            AddressLine1 = store.AddressLine1,
            City = store.City,
            State = store.State,
            PostalCode = store.PostalCode,
            Code = store.Code,
            Phone = store.Phone,
            TimeZone = store.TimeZone,
            TaxJurisdiction = store.TaxJurisdiction,
            CertificateOfAuthority = store.CertificateOfAuthority,
            ReceiptFooter = store.ReceiptFooter,
            CashMaxBill = store.CashMaxBill,
            CashRoundingIncrement = store.CashRoundingIncrement,
            Hours = [.. week.Select(day => store.OpeningHours.FirstOrDefault(h => h.Day == day) is { } open
                ? new DayHours { Day = day, IsOpen = true, Opens = open.Opens.ToTimeSpan(), Closes = open.Closes.ToTimeSpan() }
                : new DayHours { Day = day })],
        };
    }

    public StoreRequest ToRequest() => new(
        _store.Id, Name.Trim(), Blank(AddressLine1), Blank(City), Blank(State), Blank(PostalCode), TimeZone.Trim(), _store.Currency, TaxJurisdiction.Trim(),
        Blank(CertificateOfAuthority), Blank(ReceiptFooter), CashMaxBill, CashRoundingIncrement, _store.BusinessDayStartsAt,
        [.. Hours.Where(h => h.IsOpen && h.Opens is not null && h.Closes is not null)
            .Select(h => new OpeningHours(h.Day, TimeOnly.FromTimeSpan(h.Opens!.Value), TimeOnly.FromTimeSpan(h.Closes!.Value)))],
        _store.IsActive,
        Blank(Code)?.ToUpperInvariant(),
        Blank(Phone));

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

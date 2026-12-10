namespace CoffeeShop.Catalog.Features.Stores;

// Request bodies: nullable fields and string enums, so every rule answers with a field error.

internal sealed record OpeningHoursRequest(string? Day, TimeOnly? Opens, TimeOnly? Closes);

internal sealed record StoreRequest(
    Guid? Id,
    string? Name,
    string? AddressLine1,
    string? City,
    string? State,
    string? PostalCode,
    string? TimeZone,
    string? Currency,
    string? TaxJurisdiction,
    string? CertificateOfAuthority,
    string? ReceiptFooter,
    decimal? CashMaxBill,
    decimal? CashRoundingIncrement,
    TimeOnly? BusinessDayStartsAt,
    IReadOnlyList<OpeningHoursRequest>? OpeningHours,
    bool? IsActive,
    string? Code = null,
    string? Phone = null);

internal sealed record TaxRateRequest(decimal? Rate, DateOnly? EffectiveFrom);

internal sealed record TaxRuleRequest(string? TaxCategory, string? ConsumptionMode, bool? Taxable);

internal sealed record TaxRulesRequest(IReadOnlyList<TaxRuleRequest>? Rules);

internal sealed record TaxRateResponse(decimal Rate, DateOnly EffectiveFrom);

internal sealed record TaxRuleResponse(string TaxCategory, string ConsumptionMode, bool Taxable);

/// <summary>A store with all its settings; <see cref="CurrentTaxRate"/> is the rate of today's business date.</summary>
internal sealed record StoreResponse(
    Guid Id,
    string Name,
    string? AddressLine1,
    string? City,
    string? State,
    string? PostalCode,
    string TimeZone,
    string Currency,
    string TaxJurisdiction,
    string? CertificateOfAuthority,
    string? ReceiptFooter,
    decimal CashMaxBill,
    decimal CashRoundingIncrement,
    TimeOnly BusinessDayStartsAt,
    IReadOnlyList<OpeningHours> OpeningHours,
    bool IsActive,
    DateOnly BusinessDate,
    TaxRateResponse? CurrentTaxRate,
    IReadOnlyList<TaxRateResponse> TaxRates,
    IReadOnlyList<TaxRuleResponse> TaxRules,
    long Version,
    string? Code,
    string? Phone)
{
    public static StoreResponse From(Store s, DateTimeOffset now)
    {
        var today = s.BusinessDate(now);
        return new(
            s.Id, s.Name, s.AddressLine1, s.City, s.State, s.PostalCode, s.TimeZone, s.Currency, s.TaxJurisdiction,
            s.CertificateOfAuthority, s.ReceiptFooter, s.CashMaxBill, s.CashRoundingIncrement, s.BusinessDayStartsAt,
            StoreSettings.OpeningHoursOf(s), s.IsActive, today,
            s.RateOn(today) is { } current ? new TaxRateResponse(current.Rate, current.EffectiveFrom) : null,
            [.. s.TaxRates.OrderBy(r => r.EffectiveFrom).Select(r => new TaxRateResponse(r.Rate, r.EffectiveFrom))],
            [.. s.TaxRules.OrderBy(r => r.TaxCategory).ThenBy(r => r.ConsumptionMode).Select(r => new TaxRuleResponse(r.TaxCategory.ToString(), r.ConsumptionMode.ToString(), r.Taxable))],
            s.Version,
            s.Code,
            s.Phone);
    }
}

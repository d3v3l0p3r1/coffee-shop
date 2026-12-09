using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Catalog.Features.Stores;

/// <summary>Input rules of the store admin API (T17), as field errors keyed by JSON path.</summary>
internal static class StoreValidator
{
    public const int MaxNameLength = 100;
    public const int MaxTextLength = 100;
    public const int MaxFooterLength = 500;
    public const int MaxCodeLength = 32;
    public const int MaxStoreCodeLength = 8;
    public const int MaxPhoneLength = 20;
    public const decimal MaxCashRoundingIncrement = 1.00m;

    public static Dictionary<string, string[]> Store(StoreRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        void Add(string field, string message) => errors[field] = errors.TryGetValue(field, out var m) ? [.. m, message] : [message];

        if (string.IsNullOrWhiteSpace(body.Name) || body.Name.Trim().Length > MaxNameLength)
        {
            Add("name", $"Required, at most {MaxNameLength} characters.");
        }

        foreach (var (field, value) in new[] { ("addressLine1", body.AddressLine1), ("city", body.City) })
        {
            if (value is { Length: > MaxTextLength })
            {
                Add(field, $"At most {MaxTextLength} characters.");
            }
        }

        if (body.State is not null && (body.State.Length != 2 || !body.State.All(char.IsAsciiLetterUpper)))
        {
            Add("state", "Two capital letters, e.g. NY.");
        }

        if (body.PostalCode is { Length: > 10 })
        {
            Add("postalCode", "At most 10 characters.");
        }

        if (body.Code is { } code && !string.IsNullOrWhiteSpace(code) && (code.Trim().Length is < 2 or > MaxStoreCodeLength || !code.Trim().All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c))))
        {
            Add("code", $"2 to {MaxStoreCodeLength} capital letters or digits, e.g. MAN1 (receipt numbers).");
        }

        if (body.Phone is { Length: > MaxPhoneLength })
        {
            Add("phone", $"At most {MaxPhoneLength} characters.");
        }

        if (body.TimeZone is null || !TimeZoneInfo.TryFindSystemTimeZoneById(body.TimeZone, out var zone) || zone.HasIanaId is false)
        {
            Add("timeZone", "Required, an IANA time zone such as America/New_York.");
        }

        if (body.Currency is not { Length: 3 } currency || !currency.All(char.IsAsciiLetterUpper))
        {
            Add("currency", "Required, an ISO 4217 code such as USD.");
        }

        if (string.IsNullOrWhiteSpace(body.TaxJurisdiction) || body.TaxJurisdiction.Trim().Length > MaxCodeLength)
        {
            Add("taxJurisdiction", $"Required, at most {MaxCodeLength} characters, e.g. NY-NYC.");
        }

        if (body.CertificateOfAuthority is { Length: > MaxCodeLength })
        {
            Add("certificateOfAuthority", $"At most {MaxCodeLength} characters.");
        }

        if (body.ReceiptFooter is { Length: > MaxFooterLength })
        {
            Add("receiptFooter", $"At most {MaxFooterLength} characters.");
        }

        if (body.CashMaxBill is not > 0 || body.CashMaxBill != decimal.Round(body.CashMaxBill.Value, 2))
        {
            Add("cashMaxBill", "Required, more than zero, cents at most.");
        }

        if (body.CashRoundingIncrement is not (> 0 and <= MaxCashRoundingIncrement) || body.CashRoundingIncrement != decimal.Round(body.CashRoundingIncrement.Value, 2))
        {
            Add("cashRoundingIncrement", "Required, 0.01 to 1.00, e.g. 0.05.");
        }

        if (body.BusinessDayStartsAt is null)
        {
            Add("businessDayStartsAt", "Required, local time such as 04:00.");
        }

        var hours = body.OpeningHours ?? [];
        for (var i = 0; i < hours.Count; i++)
        {
            if (!Enum.TryParse<DayOfWeek>(hours[i].Day, out var day) || !Enum.IsDefined(day) || int.TryParse(hours[i].Day, out _))
            {
                Add($"openingHours[{i}].day", "A weekday name, e.g. Monday.");
            }

            if (hours[i].Opens is not { } opens || hours[i].Closes is not { } closes || opens >= closes)
            {
                Add($"openingHours[{i}].closes", "Opens and closes required; closes after opens.");
            }
        }

        if (hours.Where(h => h.Day is not null).GroupBy(h => h.Day).Any(g => g.Count() > 1))
        {
            Add("openingHours", "Each weekday once.");
        }

        return errors;
    }

    /// <summary>A rate of 0 to under 100 % with at most five decimals and a business date (the endpoint checks it is in the future).</summary>
    public static Dictionary<string, string[]> TaxRate(TaxRateRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.Rate is not (>= 0 and < 1) || body.Rate != decimal.Round(body.Rate.Value, 5))
        {
            errors["rate"] = ["Required, a fraction from 0 to under 1 with at most five decimals, e.g. 0.08875."];
        }

        if (body.EffectiveFrom is null)
        {
            errors["effectiveFrom"] = ["Required, a business date."];
        }

        return errors;
    }

    /// <summary>The rule table must be the complete matrix: every tax category × consumption mode exactly once.</summary>
    public static Dictionary<string, string[]> TaxRules(TaxRulesRequest body, out List<StoreTaxRule> rules)
    {
        var errors = new Dictionary<string, string[]>();
        var parsed = new List<StoreTaxRule>();
        rules = parsed;
        var given = body.Rules ?? [];
        for (var i = 0; i < given.Count; i++)
        {
            if (!TryParse<TaxCategory>(given[i].TaxCategory, out var category))
            {
                errors[$"rules[{i}].taxCategory"] = [$"One of {string.Join(", ", Enum.GetNames<TaxCategory>())}."];
            }

            if (!TryParse<ConsumptionMode>(given[i].ConsumptionMode, out var mode))
            {
                errors[$"rules[{i}].consumptionMode"] = [$"One of {string.Join(", ", Enum.GetNames<ConsumptionMode>())}."];
            }

            if (given[i].Taxable is null)
            {
                errors[$"rules[{i}].taxable"] = ["Required."];
            }

            if (errors.Count == 0)
            {
                parsed.Add(new StoreTaxRule { TaxCategory = category, ConsumptionMode = mode, Taxable = given[i].Taxable!.Value });
            }
        }

        if (errors.Count > 0)
        {
            return errors;
        }

        var cells = Enum.GetValues<TaxCategory>().SelectMany(c => Enum.GetValues<ConsumptionMode>().Select(m => (c, m))).ToList();
        var missing = cells.Where(cell => !parsed.Any(r => (r.TaxCategory, r.ConsumptionMode) == cell)).Select(cell => $"{cell.c}/{cell.m}").ToList();
        if (missing.Count > 0)
        {
            errors["rules"] = [$"The table must cover every tax category and consumption mode; missing: {string.Join(", ", missing)}."];
        }
        else if (parsed.Count != cells.Count)
        {
            errors["rules"] = ["Each tax category and consumption mode once."];
        }

        return errors;
    }

    private static bool TryParse<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum =>
        Enum.TryParse(value, out result) && Enum.IsDefined(result) && !int.TryParse(value, out _);
}

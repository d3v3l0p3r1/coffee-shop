using System.Security.Cryptography;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Ordering.Features.Orders;

/// <summary>Amount off, or percent (0–100) off.</summary>
internal enum DiscountType
{
    Amount,
    Percent,
}

internal sealed record Discount(DiscountType Type, decimal Value);

internal sealed record ModifierChoice(Guid OptionId, int Quantity = 1);

internal sealed record PricingLine(
    Guid LineId, Guid MenuItemId, string? SizeCode, int Quantity, IReadOnlyList<ModifierChoice>? Modifiers, string? Notes, Discount? Discount);

internal sealed record PricingInput(ConsumptionMode ConsumptionMode, IReadOnlyList<PricingLine> Lines, Discount? OrderDiscount);

/// <summary>Something the customer asked for that cannot be sold right now (item, option or combo component).</summary>
internal sealed record UnavailableItem(Guid MenuItemId, Guid? OptionId, string? Name);

internal sealed record PricedLine(
    Guid LineId,
    Guid MenuItemId,
    string Name,
    string SizeCode,
    int Quantity,
    decimal UnitPrice,
    IReadOnlyList<OrderLineModifier> Modifiers,
    decimal LineGross,
    decimal LineDiscount,
    decimal LineTotal,
    TaxCategory TaxCategory,
    bool Taxable,
    Guid? ComboId,
    Station Station,
    string? Notes);

internal sealed record PricedOrder(
    DateOnly BusinessDate,
    IReadOnlyList<PricedLine> Lines,
    decimal Subtotal,
    decimal DiscountTotal,
    decimal TaxableSubtotal,
    decimal ExemptSubtotal,
    decimal TaxRate,
    decimal TaxTotal,
    decimal Total,
    string Currency);

/// <summary>Result of <see cref="OrderCalculator.Price"/>: a priced order, or why not.</summary>
internal sealed record PricingResult(
    PricedOrder? Order, IReadOnlyDictionary<string, string[]> Errors, IReadOnlyList<UnavailableItem> Unavailable, string? StoreProblem)
{
    public static PricingResult Invalid(Dictionary<string, string[]> errors) => new(null, errors, [], null);

    public static PricingResult NotAvailable(List<UnavailableItem> items) => new(null, new Dictionary<string, string[]>(), items, null);

    public static PricingResult StoreNotReady(string problem) => new(null, new Dictionary<string, string[]>(), [], problem);
}

/// <summary>
/// Prices an order from the menu copy and the store's tax settings (T18, plan §10.1). Pure: same input, same result,
/// so quote and create agree. Steps: validate and price each line (size price + Σ option delta × option quantity,
/// times quantity); line discount, then the order discount spread over the lines pro rata to what is left of them
/// (cents rounded, the remainder on the largest line); taxable flag from the store's rule for the line's tax category
/// and the consumption mode (a combo is taxable if any component is); tax = taxable subtotal × the rate effective on the
/// business date, rounded half away from zero (<see cref="Tax"/>). Tips and cash rounding are not part of an order.
/// </summary>
internal static class OrderCalculator
{
    public const int MaxQuantity = 99;
    public const int MaxModifierQuantity = 10;
    public const int MaxNotesLength = 100;

    /// <summary>The tax of a taxable amount: half up (away from zero) to the cent. To be confirmed by the accountant; keep it here.</summary>
    public static decimal Tax(decimal taxable, decimal rate) => decimal.Round(taxable * rate, 2, MidpointRounding.AwayFromZero);

    /// <summary>The rate with the latest <c>EffectiveFrom</c> on or before <paramref name="businessDate"/>.</summary>
    public static decimal? RateOn(StoreSettingsChanged store, DateOnly businessDate) =>
        store.TaxRates.Where(r => r.EffectiveFrom <= businessDate).MaxBy(r => r.EffectiveFrom)?.Rate;

    /// <summary>Whether <paramref name="category"/> is taxable for <paramref name="mode"/>. A missing rule counts as taxable.</summary>
    public static bool IsTaxable(StoreSettingsChanged store, TaxCategory category, ConsumptionMode mode) =>
        store.TaxRules.FirstOrDefault(r => r.TaxCategory == category && r.ConsumptionMode == mode)?.Taxable ?? true;

    /// <summary>The business date of <paramref name="at"/>: the store's local time minus the hour the business day starts.</summary>
    public static DateOnly BusinessDate(StoreSettingsChanged store, DateTimeOffset at)
    {
        var local = TimeZoneInfo.ConvertTime(at, TimeZoneInfo.FindSystemTimeZoneById(store.TimeZone));
        return DateOnly.FromDateTime(local.DateTime.Add(-store.BusinessDayStartsAt.ToTimeSpan()));
    }

    /// <param name="input">The requested lines.</param>
    /// <param name="menu">Menu copy by item id: the requested items and combo components (missing or deleted ones are left out).</param>
    /// <param name="store">The store's settings.</param>
    /// <param name="businessDate">Business date of the order: decides the tax rate.</param>
    public static PricingResult Price(PricingInput input, IReadOnlyDictionary<Guid, MenuItemChanged> menu, StoreSettingsChanged store, DateOnly businessDate)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(store);
        if (RateOn(store, businessDate) is not { } rate)
        {
            return PricingResult.StoreNotReady($"The store has no sales tax rate for {businessDate:yyyy-MM-dd}.");
        }

        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var unavailable = new List<UnavailableItem>();
        Validate(input, errors);
        var drafts = new List<Draft>();
        for (var i = 0; i < input.Lines.Count; i++)
        {
            if (PriceLine(input.Lines[i], $"lines[{i}]", input.ConsumptionMode, menu, store, errors, unavailable) is { } draft)
            {
                drafts.Add(draft);
            }
        }

        if (errors.Count > 0)
        {
            return PricingResult.Invalid(errors);
        }

        if (unavailable.Count > 0)
        {
            return PricingResult.NotAvailable(unavailable);
        }

        ApplyOrderDiscount(drafts, input.OrderDiscount);
        var lines = new List<PricedLine>();
        foreach (var draft in drafts)
        {
            var line = draft.Line with { LineDiscount = draft.LineDiscount + draft.OrderShare, LineTotal = Math.Max(0m, draft.Net - draft.OrderShare) };
            lines.Add(line);
            lines.AddRange(draft.Components);
        }

        var subtotal = lines.Sum(l => l.LineGross);
        var taxable = lines.Where(l => l.Taxable).Sum(l => l.LineTotal);
        var exempt = lines.Where(l => !l.Taxable).Sum(l => l.LineTotal);
        var tax = Tax(taxable, rate);
        return new PricingResult(
            new PricedOrder(businessDate, lines, subtotal, subtotal - taxable - exempt, taxable, exempt, rate, tax, taxable + exempt + tax, store.Currency),
            errors, unavailable, null);
    }

    /// <summary>A stable id for the <paramref name="index"/>th component line of a combo line (UUID version 8 from SHA-256).</summary>
    public static Guid ComponentLineId(Guid comboLineId, int index)
    {
        Span<byte> input = stackalloc byte[20];
        comboLineId.TryWriteBytes(input);
        BitConverter.TryWriteBytes(input[16..], index);
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(input, hash);
        var bytes = hash[..16];
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    private static void Validate(PricingInput input, Dictionary<string, string[]> errors)
    {
        if (input.Lines.Count == 0)
        {
            errors["lines"] = ["An order needs at least one line."];
        }

        var duplicates = input.Lines.GroupBy(l => l.LineId).Where(g => g.Count() > 1 || g.Key == Guid.Empty).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            errors["lines"] = ["Every line needs its own non-empty lineId."];
        }

        CheckDiscount(input.OrderDiscount, "orderDiscount", errors);
    }

    private static void CheckDiscount(Discount? discount, string field, Dictionary<string, string[]> errors)
    {
        if (discount is null)
        {
            return;
        }

        if (discount.Value < 0 || (discount.Type == DiscountType.Percent && discount.Value > 100) || decimal.Round(discount.Value, 2) != discount.Value)
        {
            errors[field] = ["A discount is an amount ≥ 0 or a percent from 0 to 100, with at most 2 decimals."];
        }
    }

    private static Draft? PriceLine(
        PricingLine request,
        string field,
        ConsumptionMode mode,
        IReadOnlyDictionary<Guid, MenuItemChanged> menu,
        StoreSettingsChanged store,
        Dictionary<string, string[]> errors,
        List<UnavailableItem> unavailable)
    {
        if (request.Quantity is < 1 or > MaxQuantity)
        {
            errors[$"{field}.quantity"] = [$"Quantity is 1 to {MaxQuantity}."];
        }

        if (request.Notes is { Length: > MaxNotesLength })
        {
            errors[$"{field}.notes"] = [$"Notes are at most {MaxNotesLength} characters."];
        }

        CheckDiscount(request.Discount, $"{field}.discount", errors);
        if (!menu.TryGetValue(request.MenuItemId, out var item) || item.IsDeleted)
        {
            unavailable.Add(new UnavailableItem(request.MenuItemId, null, null));
            return null;
        }

        if (!item.IsAvailable)
        {
            unavailable.Add(new UnavailableItem(item.MenuItemId, null, item.Name));
        }

        var size = item.Sizes.FirstOrDefault(s => string.Equals(s.SizeCode, request.SizeCode, StringComparison.Ordinal))
            ?? (request.SizeCode is null && item.Sizes.Count == 1 ? item.Sizes[0] : null);
        if (size is null)
        {
            errors[$"{field}.sizeCode"] = [$"'{request.SizeCode}' is not a size of {item.Name} ({string.Join(", ", item.Sizes.Select(s => s.SizeCode))})."];
            return null;
        }

        var modifiers = PriceModifiers(item, request.Modifiers ?? [], field, errors, unavailable);
        var taxable = item.IsCombo && item.ComboComponents is { Count: > 0 } parts
            ? parts.Any(c => menu.TryGetValue(c.MenuItemId, out var part) && IsTaxable(store, part.TaxCategory, mode))
            : IsTaxable(store, item.TaxCategory, mode);
        var quantity = Math.Clamp(request.Quantity, 1, MaxQuantity);
        var gross = (size.Price + modifiers.Sum(m => m.PriceDelta * m.Quantity)) * quantity;
        var lineDiscount = request.Discount switch
        {
            null => 0m,
            { Type: DiscountType.Amount } d => Math.Min(d.Value, gross),
            { Type: DiscountType.Percent } d => Math.Min(gross, decimal.Round(gross * d.Value / 100m, 2, MidpointRounding.AwayFromZero)),
            _ => 0m,
        };
        var comboId = item.IsCombo ? request.LineId : (Guid?)null;
        var line = new PricedLine(
            request.LineId, item.MenuItemId, item.Name, size.SizeCode, quantity, size.Price, modifiers, gross, lineDiscount, gross - lineDiscount,
            item.TaxCategory, taxable, comboId, item.Station, string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim());
        var components = item.IsCombo ? Components(item, line, quantity, menu, unavailable) : [];
        return new Draft(line, components, gross - lineDiscount, lineDiscount);
    }

    private static List<OrderLineModifier> PriceModifiers(
        MenuItemChanged item, IReadOnlyList<ModifierChoice> choices, string field, Dictionary<string, string[]> errors, List<UnavailableItem> unavailable)
    {
        var options = item.ModifierGroups.SelectMany(g => g.Options.Select(o => (Group: g, Option: o))).ToDictionary(x => x.Option.OptionId);
        var chosen = new List<OrderLineModifier>();
        for (var j = 0; j < choices.Count; j++)
        {
            var choice = choices[j];
            if (!options.TryGetValue(choice.OptionId, out var found))
            {
                errors[$"{field}.modifiers[{j}].optionId"] = [$"Option {choice.OptionId} is not offered for {item.Name}."];
                continue;
            }

            if (choice.Quantity is < 1 or > MaxModifierQuantity)
            {
                errors[$"{field}.modifiers[{j}].quantity"] = [$"Option quantity is 1 to {MaxModifierQuantity}."];
                continue;
            }

            if (choices.Take(j).Any(c => c.OptionId == choice.OptionId))
            {
                errors[$"{field}.modifiers[{j}].optionId"] = ["Choose an option once; use its quantity for more."];
                continue;
            }

            if (!found.Option.IsAvailable)
            {
                unavailable.Add(new UnavailableItem(item.MenuItemId, found.Option.OptionId, found.Option.Name));
            }

            chosen.Add(new OrderLineModifier(found.Option.OptionId, found.Option.Name, found.Option.PriceDelta, choice.Quantity));
        }

        foreach (var group in item.ModifierGroups)
        {
            var count = chosen.Count(m => group.Options.Any(o => o.OptionId == m.OptionId));
            if (count < group.MinSelect || count > group.MaxSelect)
            {
                errors[$"{field}.modifiers"] = [$"{group.Name}: choose {group.MinSelect} to {group.MaxSelect} options."];
            }
        }

        return chosen;
    }

    private static List<PricedLine> Components(
        MenuItemChanged combo, PricedLine comboLine, int quantity, IReadOnlyDictionary<Guid, MenuItemChanged> menu, List<UnavailableItem> unavailable)
    {
        var lines = new List<PricedLine>();
        var parts = combo.ComboComponents ?? [];
        for (var k = 0; k < parts.Count; k++)
        {
            var part = parts[k];
            if (!menu.TryGetValue(part.MenuItemId, out var item) || item.IsDeleted || !item.IsAvailable)
            {
                unavailable.Add(new UnavailableItem(part.MenuItemId, null, item?.Name));
                continue;
            }

            var size = part.SizeCode ?? (item.Sizes.Count > 0 ? item.Sizes[0].SizeCode : null) ?? string.Empty;
            lines.Add(new PricedLine(
                ComponentLineId(comboLine.LineId, k), item.MenuItemId, item.Name, size, part.Quantity * quantity, 0m, [], 0m, 0m, 0m,
                item.TaxCategory, comboLine.Taxable, comboLine.LineId, item.Station, null));
        }

        return lines;
    }

    private static void ApplyOrderDiscount(List<Draft> drafts, Discount? discount)
    {
        var net = drafts.Sum(d => d.Net);
        if (discount is null || net <= 0m)
        {
            return;
        }

        var total = discount.Type == DiscountType.Amount
            ? Math.Min(discount.Value, net)
            : Math.Min(net, decimal.Round(net * discount.Value / 100m, 2, MidpointRounding.AwayFromZero));
        foreach (var draft in drafts)
        {
            draft.OrderShare = decimal.Round(total * draft.Net / net, 2, MidpointRounding.AwayFromZero);
        }

        var largest = drafts.OrderByDescending(d => d.Net).First();
        largest.OrderShare += total - drafts.Sum(d => d.OrderShare);
    }

    private sealed class Draft(PricedLine line, List<PricedLine> components, decimal net, decimal lineDiscount)
    {
        public PricedLine Line { get; } = line;

        public List<PricedLine> Components { get; } = components;

        public decimal Net { get; } = net;

        public decimal LineDiscount { get; } = lineDiscount;

        public decimal OrderShare { get; set; }
    }
}

using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;

namespace CoffeeShop.Catalog.Features.Stores;

/// <summary>Applies store settings and publishes them: <c>StoreSettingsChanged</c> (key = store id) and snapshot <c>store:{id}</c>.</summary>
internal static class StoreSettings
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    public static string SnapshotKey(Guid storeId) => $"store:{storeId}";

    /// <summary>Copies a validated request onto the store (rates and rules are separate endpoints).</summary>
    public static void Apply(Store store, StoreRequest body)
    {
        store.Name = body.Name!.Trim();
        store.AddressLine1 = Clean(body.AddressLine1);
        store.City = Clean(body.City);
        store.State = Clean(body.State);
        store.PostalCode = Clean(body.PostalCode);
        store.Code = Clean(body.Code);
        store.Phone = Clean(body.Phone);
        store.TimeZone = body.TimeZone!;
        store.Currency = body.Currency!;
        store.TaxJurisdiction = body.TaxJurisdiction!.Trim();
        store.CertificateOfAuthority = Clean(body.CertificateOfAuthority);
        store.ReceiptFooter = Clean(body.ReceiptFooter);
        store.CashMaxBill = body.CashMaxBill!.Value;
        store.CashRoundingIncrement = body.CashRoundingIncrement!.Value;
        store.BusinessDayStartsAt = body.BusinessDayStartsAt!.Value;
        store.IsActive = body.IsActive ?? store.IsActive;
        var hours = (body.OpeningHours ?? [])
            .Select(h => new OpeningHours(Enum.Parse<DayOfWeek>(h.Day!), h.Opens!.Value, h.Closes!.Value))
            .OrderBy(h => h.Day)
            .ToList();
        var json = hours.Count == 0 ? null : JsonSerializer.Serialize(hours, Json);
        if (json != store.OpeningHours && !(json is not null && store.OpeningHours is not null && SameJson(json, store.OpeningHours)))
        {
            store.OpeningHours = json;
        }
    }

    public static IReadOnlyList<OpeningHours> OpeningHoursOf(Store store) =>
        store.OpeningHours is null ? [] : JsonSerializer.Deserialize<List<OpeningHours>>(store.OpeningHours, Json) ?? [];

    /// <summary>Raises the version and adds the full settings to the outbox; the caller saves.</summary>
    public static void Publish(Store store, IEventPublisher events)
    {
        store.Version++;
        var changed = new StoreSettingsChanged(
            store.Name,
            store.TimeZone,
            store.Currency,
            [.. store.TaxRates.OrderBy(r => r.EffectiveFrom).Select(r => new TaxRate(r.Rate, r.EffectiveFrom))],
            [.. store.TaxRules.OrderBy(r => r.TaxCategory).ThenBy(r => r.ConsumptionMode).Select(r => new TaxRule(r.TaxCategory, r.ConsumptionMode, r.Taxable))],
            store.CashMaxBill,
            store.CashRoundingIncrement,
            store.CertificateOfAuthority,
            store.ReceiptFooter,
            store.BusinessDayStartsAt,
            store.Version,
            store.Code,
            AddressOf(store),
            store.Phone,
            store.TaxJurisdiction)
        { StoreId = store.Id };
        events.Publish(store.Id.ToString(), changed);
        events.PublishSnapshot(CatalogTopics.MenuSnapshot, SnapshotKey(store.Id), changed);
    }

    /// <summary>One line for receipts: <c>12 Main St, New York, NY 10001</c>; null when nothing is set.</summary>
    public static string? AddressOf(Store store)
    {
        var region = string.Join(" ", new[] { store.State, store.PostalCode }.Where(p => !string.IsNullOrEmpty(p)));
        var parts = new[] { store.AddressLine1, store.City, region }.Where(p => !string.IsNullOrEmpty(p)).ToList();
        return parts.Count == 0 ? null : string.Join(", ", parts);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // jsonb normalizes whitespace and key order; compare values, not text.
    private static bool SameJson(string a, string b) =>
        JsonSerializer.Serialize(JsonSerializer.Deserialize<List<OpeningHours>>(a, Json), Json) == JsonSerializer.Serialize(JsonSerializer.Deserialize<List<OpeningHours>>(b, Json), Json);
}

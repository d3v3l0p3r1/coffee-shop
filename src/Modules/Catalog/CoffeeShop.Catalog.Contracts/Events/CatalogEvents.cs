using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Catalog.Contracts.Events;

/// <summary>Topics owned by the Catalog module.</summary>
public static class CatalogTopics
{
    /// <summary>Menu and store events, key = menuItemId (store events: storeId), 2 partitions.</summary>
    public const string MenuEvents = "catalog.menu-events.v1";

    /// <summary>Compacted latest state: keys <c>menu:{id}</c>, <c>recipe:{id}</c>, <c>store:{id}</c>. Bootstrap for new consumers.</summary>
    public const string MenuSnapshot = "catalog.menu-snapshot.v1";
}

/// <summary>A size of a menu item with its price.</summary>
public sealed record MenuItemSize(string SizeCode, string Name, decimal Price);

/// <summary>An option inside a modifier group, e.g. oat milk. <c>IsAvailable</c> (T18): false while sold out.</summary>
public sealed record ModifierOption(Guid OptionId, string Name, decimal PriceDelta, IReadOnlyList<string> Allergens, bool IsAvailable = true);

/// <summary>A group of options, e.g. "Milk" (choose 0..1).</summary>
public sealed record ModifierGroup(Guid GroupId, string Name, int MinSelect, int MaxSelect, IReadOnlyList<ModifierOption> Options);

/// <summary>A part of a combo.</summary>
public sealed record ComboComponent(Guid MenuItemId, string? SizeCode, int Quantity);

/// <summary>
/// Full state of a menu item (event-carried state transfer). <c>Version</c> increases by 1 per change; consumers
/// ignore older versions. Key = menuItemId.
/// </summary>
[EventType("coffeeshop.catalog.MenuItemChanged.v1", Topic = CatalogTopics.MenuEvents)]
public sealed record MenuItemChanged(
    Guid MenuItemId,
    Guid CategoryId,
    string CategoryName,
    string Name,
    string? Description,
    TaxCategory TaxCategory,
    bool IsCombo,
    IReadOnlyList<ComboComponent>? ComboComponents,
    IReadOnlyList<MenuItemSize> Sizes,
    IReadOnlyList<ModifierGroup> ModifierGroups,
    IReadOnlyList<string> Allergens,
    int? Calories,
    Station Station,
    bool IsAvailable,
    bool IsDeleted,
    long Version) : IntegrationEvent;

/// <summary>Why availability changed.</summary>
public enum AvailabilityReason
{
    Manual,
    StockDepleted,
    StockRestored,
}

/// <summary>A menu item was marked sold out or available again. Key = menuItemId.</summary>
[EventType("coffeeshop.catalog.MenuItemAvailabilityChanged.v1", Topic = CatalogTopics.MenuEvents)]
public sealed record MenuItemAvailabilityChanged(
    Guid MenuItemId, bool IsAvailable, AvailabilityReason Reason, Guid? IngredientId, long Version) : IntegrationEvent;

/// <summary>Informational; <see cref="MenuItemChanged"/> is also emitted with the new full state. Key = menuItemId.</summary>
[EventType("coffeeshop.catalog.PriceChanged.v1", Topic = CatalogTopics.MenuEvents)]
public sealed record PriceChanged(Guid MenuItemId, string SizeCode, decimal OldPrice, decimal NewPrice, long Version) : IntegrationEvent;

/// <summary>Quantity of one ingredient. Units: <c>g</c>, <c>ml</c>, <c>pcs</c>.</summary>
public sealed record RecipeIngredient(Guid IngredientId, decimal Quantity, string Unit);

/// <summary>Recipe of one size.</summary>
public sealed record RecipeSize(string SizeCode, IReadOnlyList<RecipeIngredient> Ingredients);

/// <summary>How a modifier changes the recipe, e.g. oat milk replaces whole milk.</summary>
public sealed record ModifierEffect(Guid OptionId, Guid IngredientId, decimal QuantityDelta, Guid? ReplacesIngredientId);

/// <summary>Recipes of a menu item changed. Key = menuItemId.</summary>
[EventType("coffeeshop.catalog.RecipeChanged.v1", Topic = CatalogTopics.MenuEvents)]
public sealed record RecipeChanged(
    Guid MenuItemId, IReadOnlyList<RecipeSize> Recipes, IReadOnlyList<ModifierEffect> ModifierEffects, long Version) : IntegrationEvent;

/// <summary>A sales tax rate valid from a date (store's business day).</summary>
public sealed record TaxRate(decimal Rate, DateOnly EffectiveFrom);

/// <summary>Whether a tax category is taxable for a consumption mode.</summary>
public sealed record TaxRule(TaxCategory TaxCategory, ConsumptionMode ConsumptionMode, bool Taxable);

/// <summary>
/// Store settings changed (time zone, tax, cash rules, receipt). Key = storeId. <c>Code</c>, <c>Address</c> (one line)
/// and <c>Phone</c> were added for receipts (T26), <c>TaxJurisdiction</c> (e.g. <c>NY-NYC</c>) for the sales tax report
/// (T28); older events carry none.
/// </summary>
[EventType("coffeeshop.catalog.StoreSettingsChanged.v1", Topic = CatalogTopics.MenuEvents)]
public sealed record StoreSettingsChanged(
    string Name,
    string TimeZone,
    string Currency,
    IReadOnlyList<TaxRate> TaxRates,
    IReadOnlyList<TaxRule> TaxRules,
    decimal CashMaxBill,
    decimal CashRoundingIncrement,
    string? CertificateOfAuthority,
    string? ReceiptFooter,
    TimeOnly BusinessDayStartsAt,
    long Version,
    string? Code = null,
    string? Address = null,
    string? Phone = null,
    string? TaxJurisdiction = null) : IntegrationEvent;

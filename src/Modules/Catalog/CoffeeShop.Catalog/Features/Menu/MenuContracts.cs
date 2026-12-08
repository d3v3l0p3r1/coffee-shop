using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;
using Ev = CoffeeShop.Catalog.Contracts.Events;

namespace CoffeeShop.Catalog.Features.Menu;

// Request bodies of the admin API. Everything is nullable and enums are strings, so a missing or wrong field is a 400
// with a field error, not a model binding failure.

internal sealed record CategoryRequest(Guid? Id, string? Name, int? SortOrder, bool? IsActive);

internal sealed record SizeRequest(string? SizeCode, string? Name, decimal? Price);

internal sealed record ComboComponentRequest(Guid? MenuItemId, string? SizeCode, int? Quantity);

internal sealed record ItemRequest(
    Guid? Id,
    Guid? CategoryId,
    string? Name,
    string? Description,
    string? TaxCategory,
    string? Station,
    bool? IsCombo,
    int? Calories,
    IReadOnlyList<string>? Allergens,
    IReadOnlyList<SizeRequest>? Sizes,
    IReadOnlyList<Guid>? ModifierGroupIds,
    IReadOnlyList<ComboComponentRequest>? ComboComponents);

internal sealed record ModifierOptionRequest(Guid? Id, string? Name, decimal? PriceDelta, IReadOnlyList<string>? Allergens, bool? IsAvailable);

internal sealed record ModifierGroupRequest(Guid? Id, string? Name, int? MinSelect, int? MaxSelect, IReadOnlyList<ModifierOptionRequest>? Options);

internal sealed record AvailabilityRequest(bool? IsAvailable, string? Reason);

internal sealed record RecipeLineRequest(Guid? IngredientId, decimal? Quantity, string? Unit);

internal sealed record RecipeSizeRequest(string? SizeCode, IReadOnlyList<RecipeLineRequest>? Ingredients);

internal sealed record ModifierEffectRequest(Guid? OptionId, Guid? IngredientId, decimal? QuantityDelta, Guid? ReplacesIngredientId);

internal sealed record RecipeRequest(IReadOnlyList<RecipeSizeRequest>? Sizes, IReadOnlyList<ModifierEffectRequest>? ModifierEffects);

// Responses of the admin API.

internal sealed record CategoryResponse(Guid Id, string Name, int SortOrder, bool IsActive)
{
    public static CategoryResponse From(Category c) => new(c.Id, c.Name, c.SortOrder, c.IsActive);
}

internal sealed record ModifierGroupResponse(Guid Id, string Name, int MinSelect, int MaxSelect, IReadOnlyList<MenuModifierOptionDto> Options)
{
    public static ModifierGroupResponse From(ModifierGroup g) => new(
        g.Id, g.Name, g.MinSelect, g.MaxSelect,
        [.. g.Options.OrderBy(o => o.SortOrder).Select(o => new MenuModifierOptionDto(o.Id, o.Name, o.PriceDelta, o.Allergens, o.IsAvailable))]);
}

internal sealed record RecipeResponse(IReadOnlyList<Ev.RecipeSize> Sizes, IReadOnlyList<Ev.ModifierEffect> ModifierEffects);

/// <summary>An item as managers see it: everything, including deleted state and the recipe.</summary>
internal sealed record ItemResponse(
    Guid Id,
    Guid CategoryId,
    string Name,
    string? Description,
    TaxCategory TaxCategory,
    Station Station,
    bool IsCombo,
    int? Calories,
    IReadOnlyList<string> Allergens,
    IReadOnlyList<MenuSizeDto> Sizes,
    IReadOnlyList<Guid> ModifierGroupIds,
    IReadOnlyList<MenuComboComponentDto> ComboComponents,
    MenuImageDto? Image,
    bool IsAvailable,
    string? AvailabilityReason,
    string? AvailabilityNote,
    bool IsDeleted,
    long Version,
    RecipeResponse Recipe);

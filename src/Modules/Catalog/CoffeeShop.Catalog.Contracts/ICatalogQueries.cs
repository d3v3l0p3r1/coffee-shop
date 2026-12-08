using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Catalog.Contracts;

/// <summary>
/// Read-only queries other modules may run against the Catalog module. In-process today; after an
/// extraction (T44) the same interface gets an HTTP client implementation.
/// </summary>
/// <remarks>
/// Ordering uses <see cref="GetMenuItemAsync"/> to price order lines until T18 replaces the call with
/// a local menu copy built from <c>catalog.menu-events.v1</c>. The host's POS bootstrap (<c>/bff/pos/bootstrap</c>, T15)
/// uses <see cref="GetMenuAsync"/>, <see cref="GetCurrentStoreAsync"/> and <see cref="GetStaffRosterAsync"/>.
/// Store-scoped queries answer for the store of the current request.
/// </remarks>
public interface ICatalogQueries
{
    /// <summary>Returns the menu item with its current sizes and prices, or <see langword="null"/>.</summary>
    Task<MenuItemDto?> GetMenuItemAsync(Guid menuItemId, CancellationToken cancellationToken);

    /// <summary>
    /// The menu of the current store as the POS shows it: active categories with their non-deleted items (available and
    /// sold out), and the modifier groups those items use. The same document as <c>GET /api/catalog/menu</c>, cached.
    /// </summary>
    Task<MenuDto> GetMenuAsync(CancellationToken cancellationToken);

    /// <summary>The current store (T17), or <see langword="null"/> when the caller has no store or it is not configured.</summary>
    Task<StoreDto?> GetCurrentStoreAsync(CancellationToken cancellationToken);

    /// <summary>Active staff of the current store, as shown on the POS/KDS sign-in screen. Never PIN data.</summary>
    Task<IReadOnlyList<StaffRosterEntryDto>> GetStaffRosterAsync(CancellationToken cancellationToken);
}

/// <summary>A store as the POS needs it. Full settings: <c>GET /api/catalog/stores/current</c> and <c>StoreSettingsChanged</c>.</summary>
public sealed record StoreDto(Guid Id, string Name, string TimeZone, string Currency);

/// <summary>One entry of the staff roster.</summary>
public sealed record StaffRosterEntryDto(Guid Id, string DisplayName, string Role);

/// <summary>The menu of one store (T16). <see cref="ETag"/> changes whenever the content changes.</summary>
public sealed record MenuDto(string ETag, IReadOnlyList<MenuCategoryDto> Categories, IReadOnlyList<MenuModifierGroupDto> ModifierGroups);

/// <summary>An active category with its items, in menu order.</summary>
public sealed record MenuCategoryDto(Guid Id, string Name, int SortOrder, IReadOnlyList<MenuEntryDto> Items);

/// <summary>An item on the menu. <see cref="ModifierGroupIds"/> point into <see cref="MenuDto.ModifierGroups"/>.</summary>
public sealed record MenuEntryDto(
    Guid Id,
    string Name,
    string? Description,
    TaxCategory TaxCategory,
    Station Station,
    bool IsCombo,
    IReadOnlyList<MenuComboComponentDto> ComboComponents,
    IReadOnlyList<MenuSizeDto> Sizes,
    IReadOnlyList<Guid> ModifierGroupIds,
    IReadOnlyList<string> Allergens,
    int? Calories,
    MenuImageDto? Image,
    bool IsAvailable,
    string? AvailabilityReason,
    long Version);

/// <summary>A size with its price in the store currency.</summary>
public sealed record MenuSizeDto(string SizeCode, string Name, decimal Price);

/// <summary>A part of a combo.</summary>
public sealed record MenuComboComponentDto(Guid MenuItemId, string? SizeCode, int Quantity);

/// <summary>URLs of the item image: 800 px and 200 px WebP.</summary>
public sealed record MenuImageDto(string Url, string ThumbnailUrl);

/// <summary>A modifier group, e.g. "Milk" (choose 0..1).</summary>
public sealed record MenuModifierGroupDto(Guid Id, string Name, int MinSelect, int MaxSelect, IReadOnlyList<MenuModifierOptionDto> Options);

/// <summary>An option of a modifier group.</summary>
public sealed record MenuModifierOptionDto(Guid Id, string Name, decimal PriceDelta, IReadOnlyList<string> Allergens, bool IsAvailable);

/// <summary>A menu item as seen by other modules.</summary>
public sealed record MenuItemDto(Guid Id, string Name, bool IsAvailable, IReadOnlyList<MenuItemSizeDto> Sizes);

/// <summary>One size of a menu item with its price in the store currency.</summary>
public sealed record MenuItemSizeDto(string Size, decimal Price);

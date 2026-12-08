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

    /// <summary>The whole menu, available and sold-out items, ordered by category and name.</summary>
    Task<IReadOnlyList<MenuItemDto>> GetMenuAsync(CancellationToken cancellationToken);

    /// <summary>Settings of the current store, or <see langword="null"/> while stores are not configured (T17).</summary>
    Task<StoreDto?> GetCurrentStoreAsync(CancellationToken cancellationToken);

    /// <summary>Active staff of the current store, as shown on the POS/KDS sign-in screen. Never PIN data.</summary>
    Task<IReadOnlyList<StaffRosterEntryDto>> GetStaffRosterAsync(CancellationToken cancellationToken);
}

/// <summary>A store as the POS needs it. Filled in by T17 (store settings and tax configuration).</summary>
public sealed record StoreDto(Guid Id, string Name, string TimeZone, string Currency);

/// <summary>One entry of the staff roster.</summary>
public sealed record StaffRosterEntryDto(Guid Id, string DisplayName, string Role);

/// <summary>A menu item as seen by other modules.</summary>
public sealed record MenuItemDto(Guid Id, string Name, bool IsAvailable, IReadOnlyList<MenuItemSizeDto> Sizes);

/// <summary>One size of a menu item with its price in the store currency.</summary>
public sealed record MenuItemSizeDto(string Size, decimal Price);

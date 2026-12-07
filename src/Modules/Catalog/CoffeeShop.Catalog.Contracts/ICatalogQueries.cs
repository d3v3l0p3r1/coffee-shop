namespace CoffeeShop.Catalog.Contracts;

/// <summary>
/// Read-only queries other modules may run against the Catalog module. In-process today; after an
/// extraction (T44) the same interface gets an HTTP client implementation.
/// </summary>
/// <remarks>
/// Ordering uses <see cref="GetMenuItemAsync"/> to price order lines until T18 replaces the call with
/// a local menu copy built from <c>catalog.menu-events.v1</c>.
/// </remarks>
public interface ICatalogQueries
{
    /// <summary>Returns the menu item with its current sizes and prices, or <see langword="null"/>.</summary>
    Task<MenuItemDto?> GetMenuItemAsync(Guid menuItemId, CancellationToken cancellationToken);
}

/// <summary>A menu item as seen by other modules.</summary>
public sealed record MenuItemDto(Guid Id, string Name, bool IsAvailable, IReadOnlyList<MenuItemSizeDto> Sizes);

/// <summary>One size of a menu item with its price in the store currency.</summary>
public sealed record MenuItemSizeDto(string Size, decimal Price);

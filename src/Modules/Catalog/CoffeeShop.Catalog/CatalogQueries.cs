using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog;

internal sealed class CatalogQueries(CatalogDbContext db, ICurrentStore store) : ICatalogQueries
{
    public async Task<MenuItemDto?> GetMenuItemAsync(Guid menuItemId, CancellationToken cancellationToken)
    {
        var item = await db.MenuItems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == menuItemId, cancellationToken);
        return item is null ? null : ToDto(item);
    }

    public async Task<IReadOnlyList<MenuItemDto>> GetMenuAsync(CancellationToken cancellationToken) =>
        [.. (await db.MenuItems.AsNoTracking().OrderBy(x => x.Category).ThenBy(x => x.Name).ThenBy(x => x.Id).ToListAsync(cancellationToken)).Select(ToDto)];

    // Stores and their settings arrive with T17; until then the POS gets no store block.
    public Task<StoreDto?> GetCurrentStoreAsync(CancellationToken cancellationToken) => Task.FromResult<StoreDto?>(null);

    public async Task<IReadOnlyList<StaffRosterEntryDto>> GetStaffRosterAsync(CancellationToken cancellationToken) =>
        store.StoreId is null
            ? []
            : await db.Staff.AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.DisplayName).ThenBy(s => s.Id)
                .Select(s => new StaffRosterEntryDto(s.Id, s.DisplayName, s.Role))
                .ToListAsync(cancellationToken);

    private static MenuItemDto ToDto(MenuItem item) =>
        new(item.Id, item.Name, item.IsAvailable, [.. item.Sizes.Select(s => new MenuItemSizeDto(s.Size, s.Price))]);
}

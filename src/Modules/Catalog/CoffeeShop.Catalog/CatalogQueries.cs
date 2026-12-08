using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog;

internal sealed class CatalogQueries(CatalogDbContext db, ICurrentStore store, MenuCache cache) : ICatalogQueries
{
    public async Task<MenuItemDto?> GetMenuItemAsync(Guid menuItemId, CancellationToken cancellationToken)
    {
        var item = await db.MenuItems.AsNoTracking().Include(i => i.Sizes)
            .SingleOrDefaultAsync(i => i.Id == menuItemId && !i.IsDeleted, cancellationToken);
        return item is null
            ? null
            : new MenuItemDto(item.Id, item.Name, item.IsAvailable, [.. item.Sizes.OrderBy(s => s.SortOrder).Select(s => new MenuItemSizeDto(s.SizeCode, s.Price))]);
    }

    public Task<MenuDto> GetMenuAsync(CancellationToken cancellationToken) =>
        store.StoreId is { } storeId
            ? cache.GetAsync(storeId, ct => MenuReader.BuildAsync(db, ct), cancellationToken)
            : Task.FromResult(new MenuDto("\"empty\"", [], []));

    public async Task<StoreDto?> GetCurrentStoreAsync(CancellationToken cancellationToken) =>
        store.StoreId is not { } storeId
            ? null
            : await db.Stores.AsNoTracking()
                .Where(s => s.Id == storeId)
                .Select(s => new StoreDto(s.Id, s.Name, s.TimeZone, s.Currency))
                .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<StaffRosterEntryDto>> GetStaffRosterAsync(CancellationToken cancellationToken) =>
        store.StoreId is null
            ? []
            : await db.Staff.AsNoTracking()
                .Where(s => s.IsActive)
                .OrderBy(s => s.DisplayName).ThenBy(s => s.Id)
                .Select(s => new StaffRosterEntryDto(s.Id, s.DisplayName, s.Role))
                .ToListAsync(cancellationToken);
}

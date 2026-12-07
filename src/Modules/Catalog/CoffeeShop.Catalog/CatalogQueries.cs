using CoffeeShop.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog;

internal sealed class CatalogQueries(CatalogDbContext db) : ICatalogQueries
{
    public async Task<MenuItemDto?> GetMenuItemAsync(Guid menuItemId, CancellationToken cancellationToken)
    {
        var item = await db.MenuItems.AsNoTracking().SingleOrDefaultAsync(x => x.Id == menuItemId, cancellationToken);
        return item is null
            ? null
            : new MenuItemDto(item.Id, item.Name, item.IsAvailable, [.. item.Sizes.Select(s => new MenuItemSizeDto(s.Size, s.Price))]);
    }
}

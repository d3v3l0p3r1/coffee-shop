using System.Collections.Concurrent;
using CoffeeShop.Catalog.Contracts;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>
/// In-memory cache of the menu document per store (T16). Every menu write of this replica invalidates its store.
/// One replica in the MVP; with more replicas this moves to Redis (T40). A build that raced with an invalidation is
/// not cached, so a reader never keeps a menu older than the last write.
/// </summary>
internal sealed class MenuCache
{
    private readonly ConcurrentDictionary<Guid, MenuDto> _menus = new();
    private readonly ConcurrentDictionary<Guid, long> _generations = new();

    public async Task<MenuDto> GetAsync(Guid storeId, Func<CancellationToken, Task<MenuDto>> build, CancellationToken ct)
    {
        if (_menus.TryGetValue(storeId, out var cached))
        {
            return cached;
        }

        var generation = _generations.GetOrAdd(storeId, 0);
        var menu = await build(ct);
        if (_generations.TryGetValue(storeId, out var now) && now == generation)
        {
            _menus[storeId] = menu;
        }

        return menu;
    }

    public void Invalidate(Guid storeId)
    {
        _generations.AddOrUpdate(storeId, 1, (_, g) => g + 1);
        _menus.TryRemove(storeId, out _);
    }
}

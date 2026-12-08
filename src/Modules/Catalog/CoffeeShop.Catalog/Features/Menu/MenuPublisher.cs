using CoffeeShop.Messaging;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Ev = CoffeeShop.Catalog.Contracts.Events;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>
/// Turns menu writes into events (T16). A write runs in one transaction: <see cref="BeginAsync"/>, change and save
/// the data, then <see cref="ItemsChangedAsync"/> / <see cref="RecipesChangedAsync"/> read the saved state, raise each
/// affected item's <c>Version</c> and add the events and the latest state for <c>catalog.menu-snapshot.v1</c> to the
/// outbox, and <see cref="CommitAsync"/> saves, commits and invalidates the store's cached menu. Data, version and
/// events commit together or not at all.
/// </summary>
internal sealed class MenuPublisher(CatalogDbContext db, IEventPublisher events, MenuCache cache, ICurrentStore store)
{
    public static string MenuKey(Guid itemId) => $"menu:{itemId}";

    public static string RecipeKey(Guid itemId) => $"recipe:{itemId}";

    public Task<IDbContextTransaction> BeginAsync(CancellationToken ct) => db.Database.BeginTransactionAsync(ct);

    public async Task CommitAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        if (store.StoreId is { } storeId)
        {
            cache.Invalidate(storeId);
        }
    }

    /// <summary>
    /// <c>MenuItemChanged</c> with the full state for each item, version + 1, and its snapshot; a deleted item gets
    /// tombstones for <c>menu:{id}</c> and <c>recipe:{id}</c> instead. Returns the new version per item.
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, long>> ItemsChangedAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var versions = await BumpAsync(itemIds, ct);
        var items = await db.MenuItems.AsNoTracking().AsSplitQuery()
            .Include(i => i.Sizes).Include(i => i.ModifierGroups).Include(i => i.ComboComponents)
            .Where(i => itemIds.Contains(i.Id))
            .ToListAsync(ct);
        var categoryIds = items.Select(i => i.CategoryId).Distinct().ToList();
        var categories = await db.Categories.AsNoTracking().Where(c => categoryIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var groupIds = items.SelectMany(i => i.ModifierGroups).Select(g => g.GroupId).Distinct().ToList();
        var groups = await db.ModifierGroups.AsNoTracking().Include(g => g.Options)
            .Where(g => groupIds.Contains(g.Id))
            .ToDictionaryAsync(g => g.Id, ct);

        foreach (var item in items.OrderBy(i => i.Id))
        {
            var changed = ToEvent(item, versions[item.Id], categories.GetValueOrDefault(item.CategoryId, ""), groups);
            events.Publish(item.Id.ToString(), changed);
            if (item.IsDeleted)
            {
                events.PublishTombstone<Ev.MenuItemChanged>(Ev.CatalogTopics.MenuSnapshot, MenuKey(item.Id), item.StoreId);
                events.PublishTombstone<Ev.RecipeChanged>(Ev.CatalogTopics.MenuSnapshot, RecipeKey(item.Id), item.StoreId);
            }
            else
            {
                events.PublishSnapshot(Ev.CatalogTopics.MenuSnapshot, MenuKey(item.Id), changed);
            }
        }

        return versions;
    }

    /// <summary><c>RecipeChanged</c> for each item, version + 1, and its snapshot under <c>recipe:{id}</c>.</summary>
    public async Task RecipesChangedAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var versions = await BumpAsync(itemIds, ct);
        var items = await db.MenuItems.AsNoTracking().AsSplitQuery()
            .Include(i => i.RecipeLines).Include(i => i.ModifierGroups)
            .Where(i => itemIds.Contains(i.Id) && !i.IsDeleted)
            .ToListAsync(ct);
        var groupIds = items.SelectMany(i => i.ModifierGroups).Select(g => g.GroupId).Distinct().ToList();
        var effects = await db.ModifierOptions.AsNoTracking()
            .Where(o => groupIds.Contains(o.GroupId))
            .SelectMany(o => o.Effects.Select(e => new { o.GroupId, Effect = e }))
            .ToListAsync(ct);

        foreach (var item in items.OrderBy(i => i.Id))
        {
            var itemGroups = item.ModifierGroups.Select(g => g.GroupId).ToHashSet();
            var recipe = new Ev.RecipeChanged(
                item.Id,
                Recipe(item),
                [.. effects.Where(e => itemGroups.Contains(e.GroupId)).Select(e => ToEffect(e.Effect)).OrderBy(e => e.OptionId).ThenBy(e => e.IngredientId)],
                versions[item.Id])
            { StoreId = item.StoreId };
            events.Publish(item.Id.ToString(), recipe);
            events.PublishSnapshot(Ev.CatalogTopics.MenuSnapshot, RecipeKey(item.Id), recipe);
        }
    }

    public static IReadOnlyList<Ev.RecipeSize> Recipe(MenuItem item) =>
    [
        .. item.RecipeLines.GroupBy(l => l.SizeCode).OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new Ev.RecipeSize(g.Key, [.. g.OrderBy(l => l.IngredientId).Select(l => new Ev.RecipeIngredient(l.IngredientId, l.Quantity, l.Unit))])),
    ];

    public static Ev.ModifierEffect ToEffect(ModifierEffect e) => new(e.OptionId, e.IngredientId, e.QuantityDelta, e.ReplacesIngredientId);

    private async Task<Dictionary<Guid, long>> BumpAsync(IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        var tracked = await db.MenuItems.Where(i => itemIds.Contains(i.Id)).ToListAsync(ct);
        foreach (var item in tracked)
        {
            item.Version++;
        }

        return tracked.ToDictionary(i => i.Id, i => i.Version);
    }

    private static Ev.MenuItemChanged ToEvent(MenuItem item, long version, string categoryName, Dictionary<Guid, ModifierGroup> groups) =>
        new(
            item.Id,
            item.CategoryId,
            categoryName,
            item.Name,
            item.Description,
            item.TaxCategory,
            item.IsCombo,
            item.IsCombo ? [.. item.ComboComponents.OrderBy(c => c.ComponentItemId).Select(c => new Ev.ComboComponent(c.ComponentItemId, c.SizeCode, c.Quantity))] : null,
            [.. item.Sizes.OrderBy(s => s.SortOrder).Select(s => new Ev.MenuItemSize(s.SizeCode, s.Name, s.Price))],
            [
                .. item.ModifierGroups.OrderBy(l => l.SortOrder)
                    .Where(l => groups.ContainsKey(l.GroupId))
                    .Select(l => groups[l.GroupId])
                    .Select(g => new Ev.ModifierGroup(g.Id, g.Name, g.MinSelect, g.MaxSelect,
                        [.. g.Options.OrderBy(o => o.SortOrder).Select(o => new Ev.ModifierOption(o.Id, o.Name, o.PriceDelta, o.Allergens, o.IsAvailable))])),
            ],
            item.Allergens,
            item.Calories,
            item.Station,
            item.IsAvailable,
            item.IsDeleted,
            version)
        { StoreId = item.StoreId };
}

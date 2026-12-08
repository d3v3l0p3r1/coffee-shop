using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Ordering.Features.Replicas;

/// <summary>
/// Writes to the replicas. Every write is one SQL statement that applies only a newer version, so the live consumer
/// and the snapshot bootstrap can run at the same time and events may arrive twice or out of order.
/// </summary>
internal static class ReplicaStore
{
    public static Task<int> ApplyAsync(OrderingDbContext db, MenuItemChanged item, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(item, EventSerialization.Options);
        return db.Database.ExecuteSqlAsync($$"""
            INSERT INTO menu_item_replicas (store_id, menu_item_id, version, payload, is_available, is_deleted)
            VALUES ({{item.StoreId}}, {{item.MenuItemId}}, {{item.Version}}, CAST({{payload}} AS jsonb), {{item.IsAvailable}}, {{item.IsDeleted}})
            ON CONFLICT (store_id, menu_item_id) DO UPDATE
            SET version = excluded.version, payload = excluded.payload, is_available = excluded.is_available, is_deleted = excluded.is_deleted
            WHERE menu_item_replicas.version < excluded.version
            """, ct);
    }

    public static Task<int> ApplyAsync(OrderingDbContext db, MenuItemAvailabilityChanged change, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($$"""
            UPDATE menu_item_replicas
            SET version = {{change.Version}}, is_available = {{change.IsAvailable}},
                payload = jsonb_set(jsonb_set(payload, '{isAvailable}', to_jsonb({{change.IsAvailable}})), '{version}', to_jsonb({{change.Version}}))
            WHERE store_id = {{change.StoreId}} AND menu_item_id = {{change.MenuItemId}} AND version < {{change.Version}}
            """, ct);

    public static Task<int> ApplyAsync(OrderingDbContext db, StoreSettingsChanged settings, CancellationToken ct)
    {
        var payload = JsonSerializer.Serialize(settings, EventSerialization.Options);
        return db.Database.ExecuteSqlAsync($$"""
            INSERT INTO store_replicas (store_id, version, payload)
            VALUES ({{settings.StoreId}}, {{settings.Version}}, CAST({{payload}} AS jsonb))
            ON CONFLICT (store_id) DO UPDATE SET version = excluded.version, payload = excluded.payload
            WHERE store_replicas.version < excluded.version
            """, ct);
    }

    /// <summary>A snapshot tombstone: the item was deleted (its version is not known, so only the flag changes).</summary>
    public static Task<int> DeleteMenuItemAsync(OrderingDbContext db, Guid storeId, Guid menuItemId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($$"""
            UPDATE menu_item_replicas SET is_deleted = true, payload = jsonb_set(payload, '{isDeleted}', 'true')
            WHERE store_id = {{storeId}} AND menu_item_id = {{menuItemId}}
            """, ct);

    /// <summary>The store's items among <paramref name="ids"/> (deleted ones left out).</summary>
    public static async Task<Dictionary<Guid, MenuItemChanged>> MenuItemsAsync(OrderingDbContext db, Guid storeId, IReadOnlyCollection<Guid> ids, CancellationToken ct)
    {
        var rows = await db.MenuItemReplicas.AsNoTracking().IgnoreQueryFilters()
            .Where(r => r.StoreId == storeId && ids.Contains(r.MenuItemId) && !r.IsDeleted)
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.MenuItemId, r => r.Item());
    }

    public static async Task<StoreSettingsChanged?> StoreAsync(OrderingDbContext db, Guid storeId, CancellationToken ct) =>
        (await db.StoreReplicas.AsNoTracking().IgnoreQueryFilters().SingleOrDefaultAsync(r => r.StoreId == storeId, ct))?.Settings();
}

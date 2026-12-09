using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments.Features.Stores;

/// <summary>Keeps <see cref="StoreReplica"/> current from <c>catalog.menu-events.v1</c>; an older version changes nothing.</summary>
internal sealed class StoreSettingsChangedHandler(PaymentsDbContext db) : IEventHandler<StoreSettingsChanged>
{
    public Task HandleAsync(StoreSettingsChanged @event, MessageContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(@event);
        var payload = JsonSerializer.Serialize(@event, EventSerialization.Options);
        return db.Database.ExecuteSqlAsync($$"""
            INSERT INTO store_replicas (store_id, version, time_zone, business_day_starts_at, payload)
            VALUES ({{@event.StoreId}}, {{@event.Version}}, {{@event.TimeZone}}, {{@event.BusinessDayStartsAt}}, CAST({{payload}} AS jsonb))
            ON CONFLICT (store_id) DO UPDATE SET version = excluded.version, time_zone = excluded.time_zone,
                business_day_starts_at = excluded.business_day_starts_at, payload = excluded.payload
            WHERE store_replicas.version < excluded.version
            """, cancellationToken);
    }
}

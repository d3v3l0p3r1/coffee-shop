using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;

namespace CoffeeShop.Ordering.Features.Replicas;

/// <summary>Keeps the menu copy current from <c>catalog.menu-events.v1</c>.</summary>
internal sealed class MenuItemChangedHandler(OrderingDbContext db) : IEventHandler<MenuItemChanged>
{
    public Task HandleAsync(MenuItemChanged @event, MessageContext context, CancellationToken cancellationToken) =>
        ReplicaStore.ApplyAsync(db, @event, cancellationToken);
}

/// <summary>Sold out / available again.</summary>
internal sealed class MenuItemAvailabilityChangedHandler(OrderingDbContext db) : IEventHandler<MenuItemAvailabilityChanged>
{
    public Task HandleAsync(MenuItemAvailabilityChanged @event, MessageContext context, CancellationToken cancellationToken) =>
        ReplicaStore.ApplyAsync(db, @event, cancellationToken);
}

/// <summary>Keeps the store copy (time zone, business day, tax rates and rules, cash rounding) current.</summary>
internal sealed class StoreSettingsChangedHandler(OrderingDbContext db) : IEventHandler<StoreSettingsChanged>
{
    public Task HandleAsync(StoreSettingsChanged @event, MessageContext context, CancellationToken cancellationToken) =>
        ReplicaStore.ApplyAsync(db, @event, cancellationToken);
}

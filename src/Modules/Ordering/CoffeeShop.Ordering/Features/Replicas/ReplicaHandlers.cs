using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Features.Orders;

namespace CoffeeShop.Ordering.Features.Replicas;

/// <summary>Keeps the menu copy current from <c>catalog.menu-events.v1</c>; a real change tells the store's POS screens.</summary>
internal sealed class MenuItemChangedHandler(OrderingDbContext db, OrderNotifications notifications) : IEventHandler<MenuItemChanged>
{
    public async Task HandleAsync(MenuItemChanged @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (await ReplicaStore.ApplyAsync(db, @event, cancellationToken) > 0)
        {
            notifications.AddMenuChanged(@event.StoreId);
        }
    }
}

/// <summary>Sold out / available again.</summary>
internal sealed class MenuItemAvailabilityChangedHandler(OrderingDbContext db, OrderNotifications notifications) : IEventHandler<MenuItemAvailabilityChanged>
{
    public async Task HandleAsync(MenuItemAvailabilityChanged @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (await ReplicaStore.ApplyAsync(db, @event, cancellationToken) > 0)
        {
            notifications.AddMenuChanged(@event.StoreId);
        }
    }
}

/// <summary>Keeps the store copy (time zone, business day, tax rates and rules, cash rounding) current.</summary>
internal sealed class StoreSettingsChangedHandler(OrderingDbContext db, OrderNotifications notifications) : IEventHandler<StoreSettingsChanged>
{
    public async Task HandleAsync(StoreSettingsChanged @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (await ReplicaStore.ApplyAsync(db, @event, cancellationToken) > 0)
        {
            notifications.AddMenuChanged(@event.StoreId);
        }
    }
}

using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Persistence;

namespace CoffeeShop.Ordering.Features.Replicas;

/// <summary>Ordering's copy of one menu item: the latest <see cref="MenuItemChanged"/> by version (T18).</summary>
internal sealed class MenuItemReplica : IStoreScoped
{
    public Guid StoreId { get; set; }
    public Guid MenuItemId { get; set; }
    public long Version { get; set; }

    /// <summary>The <see cref="MenuItemChanged"/> as JSON.</summary>
    public required string Payload { get; set; }

    public bool IsAvailable { get; set; }
    public bool IsDeleted { get; set; }

    public MenuItemChanged Item() => JsonSerializer.Deserialize<MenuItemChanged>(Payload, EventSerialization.Options)!;
}

/// <summary>Ordering's copy of a store's settings: the latest <see cref="StoreSettingsChanged"/> by version.</summary>
internal sealed class StoreReplica : IStoreScoped
{
    public Guid StoreId { get; set; }
    public long Version { get; set; }

    /// <summary>The <see cref="StoreSettingsChanged"/> as JSON.</summary>
    public required string Payload { get; set; }

    public StoreSettingsChanged Settings() => JsonSerializer.Deserialize<StoreSettingsChanged>(Payload, EventSerialization.Options)!;
}

using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>A menu category, e.g. "Coffee". Deleting one deactivates it (only possible while it has no live items).</summary>
[Audited]
internal sealed class Category : IStoreScoped, IAuditable, IAggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public required string Name { get; set; }
    public int SortOrder { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
}

/// <summary>
/// A menu item with its sizes, modifier groups, combo parts and recipe. <see cref="Version"/> increases by 1 per
/// published change; consumers ignore events with an older version. Deleting sets <see cref="IsDeleted"/>.
/// </summary>
[Audited]
internal sealed class MenuItem : IStoreScoped, IAuditable, IAggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public Guid CategoryId { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public TaxCategory TaxCategory { get; set; }
    public Station Station { get; set; }
    public bool IsCombo { get; set; }

    /// <summary>Blob path prefix <c>{storeId}/{itemId}/{hash}</c>; files <c>{hash}.webp</c> (800 px) and <c>{hash}-200.webp</c>.</summary>
    public string? ImagePath { get; set; }

    public int? Calories { get; set; }
    public List<string> Allergens { get; set; } = [];
    public bool IsAvailable { get; set; } = true;
    public AvailabilityReason? AvailabilityReason { get; set; }

    /// <summary>Free-text note of the last manual availability change, e.g. "out of oat milk until Friday".</summary>
    public string? AvailabilityNote { get; set; }

    public bool IsDeleted { get; set; }

    /// <summary>Raised by every published change (<see cref="MenuPublisher"/>); the audit row of that change says enough.</summary>
    [AuditIgnore]
    public long Version { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public List<MenuItemSize> Sizes { get; set; } = [];
    public List<MenuItemModifierGroup> ModifierGroups { get; set; } = [];
    public List<ComboComponent> ComboComponents { get; set; } = [];
    public List<RecipeLine> RecipeLines { get; set; } = [];
}

/// <summary>A size of an item with its price, e.g. <c>M</c> "Medium" $4.50.</summary>
[Audited]
internal sealed class MenuItemSize
{
    public Guid MenuItemId { get; set; }
    public required string SizeCode { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A modifier group with its options, e.g. "Milk" (min 0, max 1). Shared by the items that use it.</summary>
[Audited]
internal sealed class ModifierGroup : IStoreScoped, IAuditable, IAggregateRoot
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public required string Name { get; set; }
    public int MinSelect { get; set; }
    public int MaxSelect { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    public List<ModifierOption> Options { get; set; } = [];
}

/// <summary>An option of a modifier group, e.g. "Oat milk" +$0.75.</summary>
[Audited]
internal sealed class ModifierOption
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid GroupId { get; set; }
    public required string Name { get; set; }
    public decimal PriceDelta { get; set; }
    public List<string> Allergens { get; set; } = [];
    public bool IsAvailable { get; set; } = true;
    public int SortOrder { get; set; }

    public List<ModifierEffect> Effects { get; set; } = [];
}

/// <summary>A modifier group used by an item, in the item's order.</summary>
[Audited]
internal sealed class MenuItemModifierGroup
{
    public Guid MenuItemId { get; set; }
    public Guid GroupId { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A part of a combo item: another (non-combo) item, optionally a fixed size.</summary>
[Audited]
internal sealed class ComboComponent
{
    public Guid ComboItemId { get; set; }
    public Guid ComponentItemId { get; set; }
    public string? SizeCode { get; set; }
    public int Quantity { get; set; }
}

/// <summary>One ingredient of one size of an item (bill of materials). Units <c>g</c>, <c>ml</c>, <c>pcs</c>.</summary>
[Audited]
internal sealed class RecipeLine
{
    public Guid MenuItemId { get; set; }
    public required string SizeCode { get; set; }
    public Guid IngredientId { get; set; }
    public decimal Quantity { get; set; }
    public required string Unit { get; set; }
}

/// <summary>How choosing an option changes the recipe, e.g. oat milk replaces whole milk, an extra shot adds 18 g of beans.</summary>
[Audited]
internal sealed class ModifierEffect
{
    public Guid OptionId { get; set; }
    public Guid IngredientId { get; set; }
    public decimal QuantityDelta { get; set; }
    public Guid? ReplacesIngredientId { get; set; }
}

/// <summary>Local view of Inventory's state: an ingredient of the store that ran out. Filled by T29's stock event handlers.</summary>
internal sealed class DepletedIngredient : IStoreScoped
{
    public Guid StoreId { get; set; }
    public Guid IngredientId { get; set; }
    public DateTimeOffset DepletedAt { get; set; }
}

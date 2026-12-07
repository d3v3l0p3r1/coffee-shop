using CoffeeShop.Messaging;

namespace CoffeeShop.Inventory.Contracts.Events;

/// <summary>Topics owned by the Inventory module.</summary>
public static class InventoryTopics
{
    /// <summary>Stock events, key = ingredientId, 2 partitions.</summary>
    public const string StockEvents = "inventory.stock-events.v1";
}

/// <summary>An ingredient dropped to or below its reorder threshold. Key = ingredientId.</summary>
[EventType("coffeeshop.inventory.StockLevelLow.v1", Topic = InventoryTopics.StockEvents)]
public sealed record StockLevelLow(Guid IngredientId, string Name, decimal QuantityOnHand, decimal ReorderThreshold, string Unit) : IntegrationEvent;

/// <summary>An ingredient ran out. Catalog marks dependent items sold out. Key = ingredientId.</summary>
[EventType("coffeeshop.inventory.StockDepleted.v1", Topic = InventoryTopics.StockEvents)]
public sealed record StockDepleted(Guid IngredientId, string Name, string Unit) : IntegrationEvent;

/// <summary>Why stock changed by hand.</summary>
public enum StockAdjustmentReason
{
    Delivery,
    Count,
    Waste,
    Correction,
}

/// <summary>Stock was adjusted. Key = ingredientId.</summary>
[EventType("coffeeshop.inventory.StockAdjusted.v1", Topic = InventoryTopics.StockEvents)]
public sealed record StockAdjusted(
    Guid IngredientId, decimal Delta, decimal QuantityOnHand, string Unit, StockAdjustmentReason Reason, Guid? AdjustedByStaffId) : IntegrationEvent;

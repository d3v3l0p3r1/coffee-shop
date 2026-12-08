namespace CoffeeShop.Ordering.Contracts;

/// <summary>Eat in or take away. Decides whether a line is taxable (NY sales tax rules).</summary>
public enum ConsumptionMode
{
    DineIn,
    ToGo,
}

/// <summary>Where the order came from.</summary>
public enum OrderChannel
{
    Counter,
    Online,
}

/// <summary>Sales tax category of a menu item.</summary>
public enum TaxCategory
{
    PreparedFoodAndDrink,
    PackagedGroceryFood,
    NonFood,
    NotTaxable,
}

/// <summary>Where a line is prepared.</summary>
public enum Station
{
    Bar,
    Food,
}

/// <summary>How an order is paid.</summary>
public enum PaymentMethod
{
    Card,
    Cash,
}

/// <summary>A chosen modifier option on an order line, e.g. oat milk (+0.75).</summary>
public sealed record OrderLineModifier(Guid OptionId, string Name, decimal PriceDelta, int Quantity);

/// <summary>One line of an order, as carried by the order events.</summary>
/// <param name="LineId">Stable id of the line inside the order.</param>
/// <param name="MenuItemId">Catalog menu item.</param>
/// <param name="Name">Item name at order time.</param>
/// <param name="SizeCode">Size code, e.g. <c>M</c>.</param>
/// <param name="Quantity">Number of items.</param>
/// <param name="UnitPrice">Base size price, before modifiers.</param>
/// <param name="Modifiers">Chosen modifiers.</param>
/// <param name="LineTotal">(UnitPrice + Σ modifier deltas) × Quantity − line discount.</param>
/// <param name="TaxCategory">Tax category of the item.</param>
/// <param name="Taxable">Result of the tax rules for this order's consumption mode.</param>
/// <param name="ComboId">Combo this line belongs to, if any.</param>
/// <param name="Station">Where it is prepared.</param>
/// <param name="Notes">Free text for the barista.</param>
public sealed record OrderLine(
    Guid LineId,
    Guid MenuItemId,
    string Name,
    string SizeCode,
    int Quantity,
    decimal UnitPrice,
    IReadOnlyList<OrderLineModifier> Modifiers,
    decimal LineTotal,
    TaxCategory TaxCategory,
    bool Taxable,
    Guid? ComboId,
    Station Station,
    string? Notes);

/// <summary>Topics owned by the Ordering module.</summary>
public static class OrderingTopics
{
    /// <summary>All order events, key = orderId, 4 partitions.</summary>
    public const string OrderEvents = "ordering.order-events.v1";
}

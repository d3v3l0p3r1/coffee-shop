namespace CoffeeShop.Messaging;

/// <summary>A Kafka topic (an event hub in Azure) with its partition count and retention.</summary>
public sealed record TopicDefinition(string Name, int Partitions, bool Compacted = false);

/// <summary>
/// Every topic in the system (plan §7.2, T07 topic table). Event Hubs Standard allows 10 event hubs per
/// namespace; this list uses 9. Adding a topic needs a decision. Bicep (T11) creates the same list in Azure.
/// </summary>
public static class TopicCatalog
{
    /// <summary>All topics with their partition counts.</summary>
    public static IReadOnlyList<TopicDefinition> All { get; } =
    [
        new("catalog.menu-events.v1", 2),
        new("catalog.menu-snapshot.v1", 2, Compacted: true),
        new("ordering.order-events.v1", 4),
        new("payments.payment-events.v1", 4),
        new("barista.ticket-events.v1", 2),
        new("inventory.stock-events.v1", 2),
        new("loyalty.points-events.v1", 2),
        new("platform.retry.v1", 2),
        new("platform.dlq.v1", 2),
    ];
}

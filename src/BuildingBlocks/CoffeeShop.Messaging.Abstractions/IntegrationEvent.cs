namespace CoffeeShop.Messaging;

/// <summary>
/// Base record of every event that crosses a module boundary over Kafka. Payload is JSON (camelCase, enums as
/// strings); the envelope (id, type, trace, correlation) travels in Kafka headers, see <see cref="EventHeaders"/>.
/// </summary>
public abstract record IntegrationEvent
{
    /// <summary>Store the event belongs to. Also sent as header <c>store-id</c>.</summary>
    public required Guid StoreId { get; init; }

    /// <summary>When the business fact happened, UTC.</summary>
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// CloudEvents type and Kafka topic of an event, e.g.
/// <c>[EventType("coffeeshop.ordering.OrderPlaced.v1", Topic = OrderingTopics.OrderEvents)]</c>.
/// A breaking change needs a new type (<c>.v2</c>), never an edit in place.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class EventTypeAttribute(string type) : Attribute
{
    /// <summary>The <c>ce_type</c> header value.</summary>
    public string Type { get; } = type;

    /// <summary>The topic the event is published to.</summary>
    public required string Topic { get; init; }
}

namespace CoffeeShop.Messaging;

/// <summary>
/// Publishes integration events from business code through the transactional outbox (plan §7.4): the event becomes
/// a row of the owning module's <c>outbox_messages</c>, in that module's DbContext of the current scope.
/// </summary>
public interface IEventPublisher
{
    /// <summary>
    /// Adds the event to the outbox. Nothing is sent until <c>SaveChangesAsync</c> commits, and then it is sent even if
    /// the process dies right after. <paramref name="key"/> keeps related events in order on one partition.
    /// Inside a handler the causation and correlation ids come from the message being handled.
    /// </summary>
    void Publish<TEvent>(string key, TEvent @event)
        where TEvent : IntegrationEvent;

    /// <summary>
    /// Adds the latest full state of an entity for a compacted snapshot <paramref name="topic"/> (e.g.
    /// <c>catalog.menu-snapshot.v1</c>) to the outbox, under <paramref name="key"/> (e.g. <c>menu:{id}</c>). Compaction keeps
    /// the last value per key, so a new consumer rebuilds the current state from that topic alone.
    /// </summary>
    void PublishSnapshot<TEvent>(string topic, string key, TEvent state)
        where TEvent : IntegrationEvent;

    /// <summary>
    /// Adds a tombstone (null value) for <paramref name="key"/> on a compacted snapshot <paramref name="topic"/> to the
    /// outbox: the entity was deleted and compaction drops the key. <typeparamref name="TEvent"/> is the type the key carried.
    /// </summary>
    void PublishTombstone<TEvent>(string topic, string key, Guid storeId)
        where TEvent : IntegrationEvent;
}

/// <summary>
/// A ready-to-send Kafka message. Built by the outbox publisher and sent by the relay, never built by business code.
/// <see cref="Payload"/> is <see langword="null"/> for a tombstone on a compacted topic.
/// </summary>
public sealed record OutgoingMessage(string Topic, string Key, string? Payload, IReadOnlyDictionary<string, string> Headers);

/// <summary>Low-level producer. Only the outbox relay, retry/DLQ routing and the DLQ replay tool use it; business code uses <see cref="IEventPublisher"/>.</summary>
public interface IKafkaProducer
{
    Task ProduceAsync(OutgoingMessage message, CancellationToken cancellationToken);
}

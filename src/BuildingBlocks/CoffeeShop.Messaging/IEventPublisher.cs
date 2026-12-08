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
}

/// <summary>A ready-to-send Kafka message. Built by the outbox publisher and sent by the relay, never built by business code.</summary>
public sealed record OutgoingMessage(string Topic, string Key, string Payload, IReadOnlyDictionary<string, string> Headers);

/// <summary>Low-level producer. Only the outbox relay, retry/DLQ routing and the DLQ replay tool use it; business code uses <see cref="IEventPublisher"/>.</summary>
public interface IKafkaProducer
{
    Task ProduceAsync(OutgoingMessage message, CancellationToken cancellationToken);
}

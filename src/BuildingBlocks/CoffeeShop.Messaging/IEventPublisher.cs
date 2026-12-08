namespace CoffeeShop.Messaging;

/// <summary>Publishes integration events from business code. T09 turns this into the transactional outbox.</summary>
public interface IEventPublisher
{
    /// <summary>Publishes the event to its topic. <paramref name="key"/> keeps related events in order on one partition.</summary>
    Task PublishAsync<TEvent>(string key, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent;
}

/// <summary>A ready-to-send Kafka message. Built by the publisher (later the outbox relay), never by business code.</summary>
public sealed record OutgoingMessage(string Topic, string Key, string Payload, IReadOnlyDictionary<string, string> Headers);

/// <summary>Low-level producer. Only the outbox relay (T09) and the messaging building block use it.</summary>
public interface IKafkaProducer
{
    Task ProduceAsync(OutgoingMessage message, CancellationToken cancellationToken);
}

using System.Text.Json;
using CoffeeShop.Contracts;
using Confluent.Kafka;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

internal sealed class KafkaEventPublisher : IEventPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaEventPublisher(IOptions<KafkaOptions> options)
    {
        var config = new ProducerConfig
        {
            Acks = Acks.All,
            // Self-hosted Kafka supports idempotent producers; keep it off for Event Hubs (Standard tier).
            EnableIdempotence = string.IsNullOrWhiteSpace(options.Value.ConnectionString),
        };
        options.Value.Apply(config);
        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public async Task PublishAsync<TEvent>(string key, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent
    {
        var message = new Message<string, string>
        {
            Key = key,
            Value = JsonSerializer.Serialize(@event, EventSerializer.Options),
            Headers = new Headers { { "event-type", System.Text.Encoding.UTF8.GetBytes(typeof(TEvent).Name) } },
        };
        await _producer.ProduceAsync(EventSerializer.TopicFor(typeof(TEvent)), message, cancellationToken);
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }
}

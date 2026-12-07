using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>
/// Publishes an event to its topic with the CloudEvents envelope in headers. Direct publishing is temporary:
/// T09 routes every publish through the module's outbox and T08 rebuilds the producer.
/// </summary>
internal sealed class KafkaEventPublisher : IEventPublisher, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaEventPublisher(IOptions<KafkaOptions> options)
    {
        var config = new ProducerConfig
        {
            Acks = Acks.All,
            // Self-hosted Kafka supports idempotent producers; keep it off for Event Hubs until verified (T08).
            EnableIdempotence = string.IsNullOrWhiteSpace(options.Value.ConnectionString),
        };
        options.Value.Apply(config);
        _producer = new ProducerBuilder<string, string>(config).Build();
    }

    public async Task PublishAsync<TEvent>(string key, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(@event);
        var descriptor = EventTypeRegistry.Describe(typeof(TEvent));
        var message = new Message<string, string>
        {
            Key = key,
            Value = JsonSerializer.Serialize(@event, EventSerialization.Options),
            Headers = Envelope(descriptor.Type, key, @event),
        };
        await _producer.ProduceAsync(descriptor.Topic, message, cancellationToken);
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }

    internal static Headers Envelope(string type, string key, IntegrationEvent @event)
    {
        var module = type.Split('.') is [_, var name, ..] ? name : "unknown";
        var headers = new Headers
        {
            { EventHeaders.SpecVersion, Utf8(EventHeaders.SpecVersionValue) },
            { EventHeaders.Id, Utf8(Guid.CreateVersion7().ToString()) },
            { EventHeaders.Type, Utf8(type) },
            { EventHeaders.Source, Utf8($"/coffeeshop/{module}") },
            { EventHeaders.Time, Utf8(@event.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture)) },
            { EventHeaders.Subject, Utf8(key) },
            { EventHeaders.ContentType, Utf8(EventHeaders.JsonContentType) },
            { EventHeaders.StoreId, Utf8(@event.StoreId.ToString()) },
        };
        if (Activity.Current is { } activity)
        {
            headers.Add(EventHeaders.TraceParent, Utf8(activity.Id!));
            if (activity.TraceStateString is { Length: > 0 } state)
            {
                headers.Add(EventHeaders.TraceState, Utf8(state));
            }
        }

        return headers;
    }

    private static byte[] Utf8(string value) => Encoding.UTF8.GetBytes(value);
}

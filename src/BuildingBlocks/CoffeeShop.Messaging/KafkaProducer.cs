using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;

namespace CoffeeShop.Messaging;

/// <summary>The one producer of the process (thread-safe), with the plan's reliability settings (§7.4).</summary>
internal sealed class KafkaProducer : IKafkaProducer, IDisposable
{
    private readonly IProducer<string, string> _producer;

    public KafkaProducer(KafkaClientFactory factory)
    {
        _producer = factory.CreateProducer(new ProducerConfig
        {
            Acks = Acks.All,
            EnableIdempotence = factory.Options.EnableIdempotence,
            MaxInFlight = 5,
            LingerMs = 5,
            CompressionType = CompressionType.None,
            MessageTimeoutMs = 30_000,
            ClientId = factory.ClientId("producer"),
        });
    }

    public async Task ProduceAsync(OutgoingMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        using var activity = MessagingTelemetry.Source.StartActivity($"{message.Topic} publish", ActivityKind.Producer);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", message.Topic);
        activity?.SetTag("messaging.message.id", message.Headers.GetValueOrDefault(EventHeaders.Id));

        var headers = new Headers();
        foreach (var (name, value) in message.Headers)
        {
            if (name is not EventHeaders.TraceParent and not EventHeaders.TraceState)
            {
                headers.Add(name, Encoding.UTF8.GetBytes(value));
            }
        }

        // Trace context: the producer span when tracing is on, else the context captured when the message was built.
        var traceParent = activity?.Id ?? message.Headers.GetValueOrDefault(EventHeaders.TraceParent);
        if (traceParent is not null)
        {
            headers.Add(EventHeaders.TraceParent, Encoding.UTF8.GetBytes(traceParent));
        }

        var traceState = activity?.TraceStateString ?? message.Headers.GetValueOrDefault(EventHeaders.TraceState);
        if (!string.IsNullOrEmpty(traceState))
        {
            headers.Add(EventHeaders.TraceState, Encoding.UTF8.GetBytes(traceState));
        }

        await _producer.ProduceAsync(message.Topic, new Message<string, string> { Key = message.Key, Value = message.Payload, Headers = headers }, cancellationToken);
        MessagingTelemetry.Produced.Add(1, new KeyValuePair<string, object?>("messaging.destination.name", message.Topic));
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }

    /// <summary>Builds the message for an event with the CloudEvents envelope.</summary>
    internal static OutgoingMessage Build<TEvent>(string key, TEvent @event, MessageContext? cause, Guid? messageId = null)
        where TEvent : IntegrationEvent
    {
        var descriptor = EventTypeRegistry.Describe(typeof(TEvent));
        var module = descriptor.Type.Split('.') is [_, var name, ..] ? name : "unknown";
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EventHeaders.SpecVersion] = EventHeaders.SpecVersionValue,
            [EventHeaders.Id] = (messageId ?? Guid.CreateVersion7()).ToString(),
            [EventHeaders.Type] = descriptor.Type,
            [EventHeaders.Source] = $"/coffeeshop/{module}",
            [EventHeaders.Time] = @event.OccurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            [EventHeaders.Subject] = key,
            [EventHeaders.ContentType] = EventHeaders.JsonContentType,
            [EventHeaders.StoreId] = @event.StoreId.ToString(),
            [EventHeaders.CorrelationId] = cause?.CorrelationId ?? key,
        };
        if (cause is not null)
        {
            headers[EventHeaders.CausationId] = cause.MessageId.ToString();
        }

        if (Activity.Current is { } current)
        {
            headers[EventHeaders.TraceParent] = current.Id!;
            if (current.TraceStateString is { Length: > 0 } state)
            {
                headers[EventHeaders.TraceState] = state;
            }
        }

        return new OutgoingMessage(descriptor.Topic, key, JsonSerializer.Serialize(@event, EventSerialization.Options), headers);
    }
}

/// <summary>Direct publisher (until T09 replaces it with the outbox): builds the envelope and produces.</summary>
internal sealed class DirectEventPublisher(IKafkaProducer producer, MessageContextAccessor? context = null) : IEventPublisher
{
    public Task PublishAsync<TEvent>(string key, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent =>
        producer.ProduceAsync(KafkaProducer.Build(key, @event, context?.Current), cancellationToken);
}

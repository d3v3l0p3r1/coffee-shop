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
        // From the outbox relay there is no ambient activity: continue the trace of the code that wrote the event.
        var parent = Activity.Current is null
            && ActivityContext.TryParse(message.Headers.GetValueOrDefault(EventHeaders.TraceParent), message.Headers.GetValueOrDefault(EventHeaders.TraceState), out var written)
            ? written
            : default;
        using var activity = MessagingTelemetry.Source.StartActivity($"{message.Topic} publish", ActivityKind.Producer, parent);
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

        // A null payload is a tombstone: the default string serializer sends it as a null value.
        await _producer.ProduceAsync(message.Topic, new Message<string, string> { Key = message.Key, Value = message.Payload!, Headers = headers }, cancellationToken);
        MessagingTelemetry.Produced.Add(1, new KeyValuePair<string, object?>("messaging.destination.name", message.Topic));
    }

    public void Dispose()
    {
        _producer.Flush(TimeSpan.FromSeconds(5));
        _producer.Dispose();
    }

    /// <summary>Builds the message for an event with the CloudEvents envelope, for the event's own topic or <paramref name="topic"/>.</summary>
    internal static OutgoingMessage Build<TEvent>(string key, TEvent @event, MessageContext? cause, Guid? messageId = null, string? topic = null)
        where TEvent : IntegrationEvent
    {
        var descriptor = EventTypeRegistry.Describe(typeof(TEvent));
        var headers = Headers(descriptor.Type, key, @event.StoreId, @event.OccurredAt, cause, messageId);
        return new OutgoingMessage(topic ?? descriptor.Topic, key, JsonSerializer.Serialize(@event, EventSerialization.Options), headers);
    }

    /// <summary>
    /// Builds a tombstone (null value) for <paramref name="key"/> on a compacted <paramref name="topic"/>: compaction then
    /// drops the key. The headers name the event type the key carried, so a reader knows what was deleted.
    /// </summary>
    internal static OutgoingMessage BuildTombstone<TEvent>(string topic, string key, Guid storeId, DateTimeOffset occurredAt, MessageContext? cause)
        where TEvent : IntegrationEvent
    {
        var descriptor = EventTypeRegistry.Describe(typeof(TEvent));
        return new OutgoingMessage(topic, key, Payload: null, Headers(descriptor.Type, key, storeId, occurredAt, cause, messageId: null));
    }

    private static Dictionary<string, string> Headers(string type, string key, Guid storeId, DateTimeOffset occurredAt, MessageContext? cause, Guid? messageId)
    {
        var module = type.Split('.') is [_, var name, ..] ? name : "unknown";
        var headers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EventHeaders.SpecVersion] = EventHeaders.SpecVersionValue,
            [EventHeaders.Id] = (messageId ?? Guid.CreateVersion7()).ToString(),
            [EventHeaders.Type] = type,
            [EventHeaders.Source] = $"/coffeeshop/{module}",
            [EventHeaders.Time] = occurredAt.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            [EventHeaders.Subject] = key,
            [EventHeaders.ContentType] = EventHeaders.JsonContentType,
            [EventHeaders.StoreId] = storeId.ToString(),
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

        return headers;
    }
}

using System.Text.Json;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Messaging.Outbox;

/// <summary>
/// <see cref="IEventPublisher"/> that writes an <see cref="OutboxMessage"/> to the owning module's DbContext of the
/// current scope. The owner is the module named in <c>ce_type</c> (<c>coffeeshop.&lt;module&gt;.&lt;Event&gt;.v1</c>), so
/// a module can only publish its own events and they always commit with its own data.
/// </summary>
internal sealed class OutboxEventPublisher(IServiceProvider services, MessageContextAccessor messageContext, TimeProvider clock) : IEventPublisher
{
    public void Publish<TEvent>(string key, TEvent @event)
        where TEvent : IntegrationEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(@event);
        Add(KafkaProducer.Build(key, @event, messageContext.Current), @event.StoreId);
    }

    public void PublishSnapshot<TEvent>(string topic, string key, TEvent state)
        where TEvent : IntegrationEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(state);
        Add(KafkaProducer.Build(key, state, messageContext.Current, topic: Compacted(topic)), state.StoreId);
    }

    public void PublishTombstone<TEvent>(string topic, string key, Guid storeId)
        where TEvent : IntegrationEvent
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        Add(KafkaProducer.BuildTombstone<TEvent>(Compacted(topic), key, storeId, clock.GetUtcNow(), messageContext.Current), storeId);
    }

    /// <summary>JSON of a tombstone row: jsonb <c>null</c>; the relay sends it as a null Kafka value.</summary>
    internal const string TombstonePayload = "null";

    private static string Compacted(string topic) =>
        TopicCatalog.All.Any(t => t.Name == topic && t.Compacted)
            ? topic
            : throw new ArgumentException($"'{topic}' is not a compacted topic of TopicCatalog; snapshots and tombstones go to compacted topics only.", nameof(topic));

    private void Add(OutgoingMessage message, Guid storeId)
    {
        var key = message.Key;
        var type = message.Headers[EventHeaders.Type];
        var module = ModuleOf(type);
        var registration = services.GetServices<ModuleDbContext>().FirstOrDefault(m => m.Schema == module)
            ?? throw new InvalidOperationException(
                $"Cannot publish {type}: module '{module}' has no DbContext in this host. Events go through the owning module's outbox (AddModuleDbContext).");
        var db = (DbContext)services.GetRequiredService(registration.ContextType);
        db.Set<OutboxMessage>().Add(new OutboxMessage
        {
            Id = Guid.Parse(message.Headers[EventHeaders.Id]),
            StoreId = storeId,
            Topic = message.Topic,
            MessageKey = key,
            Type = type,
            Payload = message.Payload ?? TombstonePayload,
            Headers = JsonSerializer.Serialize(message.Headers),
            CreatedAt = NextCreatedAt(clock.GetUtcNow()),
        });
    }

    private static readonly Lock CreatedAtLock = new();
    private static long _lastCreatedAtMicros;

    /// <summary>Now, truncated to Postgres' microsecond precision and strictly after the previous call.</summary>
    internal static DateTimeOffset NextCreatedAt(DateTimeOffset now)
    {
        var micros = now.UtcTicks / 10;
        lock (CreatedAtLock)
        {
            _lastCreatedAtMicros = Math.Max(micros, _lastCreatedAtMicros + 1);
            return new DateTimeOffset(_lastCreatedAtMicros * 10, TimeSpan.Zero);
        }
    }

    internal static string ModuleOf(string type) =>
        type.Split('.') is [_, var module, ..] ? module : throw new InvalidOperationException($"'{type}' is not a coffeeshop.<module>.<Event>.v<n> type.");
}

using System.Text.Json;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Messaging.Testing;

/// <summary>Thrown when an outbox or idempotency expectation does not hold.</summary>
public sealed class MessagingAssertionException : Exception
{
    public MessagingAssertionException()
    {
    }

    public MessagingAssertionException(string message) : base(message)
    {
    }

    public MessagingAssertionException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>Assertions on what a module wrote to its outbox.</summary>
public static class OutboxAssertions
{
    /// <summary>All <typeparamref name="TEvent"/>s in the outbox of <paramref name="db"/>, optionally only for <paramref name="key"/>, in write order.</summary>
    public static async Task<IReadOnlyList<TEvent>> OutboxEventsAsync<TEvent>(this DbContext db, string? key = null, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        ArgumentNullException.ThrowIfNull(db);
        var type = EventTypeRegistry.Describe(typeof(TEvent)).Type;
        var rows = await db.Set<OutboxMessage>().AsNoTracking()
            .Where(m => m.Type == type && (key == null || m.MessageKey == key))
            .OrderBy(m => m.CreatedAt).ThenBy(m => m.Sequence)
            .ToListAsync(ct);
        return [.. rows.Select(r => JsonSerializer.Deserialize<TEvent>(r.Payload, EventSerialization.Options)!)];
    }

    /// <summary>Asserts that exactly one <typeparamref name="TEvent"/> with <paramref name="key"/> was written, and returns it.</summary>
    public static async Task<TEvent> ShouldHavePublishedAsync<TEvent>(this DbContext db, string key, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        var events = await db.OutboxEventsAsync<TEvent>(key, ct);
        return events.Count == 1
            ? events[0]
            : throw new MessagingAssertionException($"Expected one {typeof(TEvent).Name} with key '{key}' in the outbox, found {events.Count}.");
    }

    /// <summary>Asserts that no <typeparamref name="TEvent"/> (with <paramref name="key"/>, if given) was written.</summary>
    public static async Task ShouldNotHavePublishedAsync<TEvent>(this DbContext db, string? key = null, CancellationToken ct = default)
        where TEvent : IntegrationEvent
    {
        var events = await db.OutboxEventsAsync<TEvent>(key, ct);
        if (events.Count != 0)
        {
            throw new MessagingAssertionException($"Expected no {typeof(TEvent).Name}{(key is null ? "" : $" with key '{key}'")} in the outbox, found {events.Count}.");
        }
    }
}

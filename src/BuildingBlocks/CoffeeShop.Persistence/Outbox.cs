using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeeShop.Persistence;

/// <summary>
/// A row of the module's <c>outbox_messages</c> table: an event written in the same transaction as the business
/// change, sent to Kafka by the outbox relay (plan §7.4). Written by <c>IEventPublisher</c>, never by hand.
/// </summary>
public sealed class OutboxMessage
{
    /// <summary><c>ce_id</c> (UUIDv7).</summary>
    public Guid Id { get; init; }

    /// <summary>Insert order (identity). Tie-breaker after <see cref="CreatedAt"/>.</summary>
    public long Sequence { get; private set; }

    public Guid StoreId { get; init; }

    public required string Topic { get; init; }

    public required string MessageKey { get; init; }

    /// <summary><c>ce_type</c>.</summary>
    public required string Type { get; init; }

    /// <summary>Event JSON (jsonb).</summary>
    public required string Payload { get; init; }

    /// <summary>Kafka headers as a JSON object (jsonb): CloudEvents attributes, trace context, correlation, causation.</summary>
    public required string Headers { get; init; }

    /// <summary>
    /// When <c>Publish</c> was called; strictly increasing within a process (microsecond steps), so the relay's
    /// <c>ORDER BY created_at</c> keeps the publish order even though EF may insert one SaveChanges' rows in another order.
    /// </summary>
    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SentAt { get; set; }

    public int Attempts { get; set; }

    public string? LastError { get; set; }
}

/// <summary>A row of the module's <c>processed_messages</c> table (the inbox): one per message and consumer.</summary>
public sealed class ProcessedMessage
{
    public Guid MessageId { get; init; }

    /// <summary><c>&lt;consumer group&gt;/&lt;handler&gt;</c>.</summary>
    public required string Consumer { get; init; }

    public DateTimeOffset ProcessedAt { get; init; }
}

/// <summary>
/// Wakes the in-process outbox relay of a module when a transaction that wrote outbox rows commits, so events leave
/// within milliseconds instead of at the next poll. Used instead of <c>LISTEN/NOTIFY</c>, which does not work through
/// PgBouncer transaction pooling; other replicas still find the rows by polling.
/// </summary>
public sealed class OutboxSignal
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _signals = new(StringComparer.Ordinal);

    /// <summary>Marks the module's outbox as having new rows.</summary>
    public void Notify(string schema)
    {
        var signal = Get(schema);
        lock (signal)
        {
            if (signal.CurrentCount == 0)
            {
                signal.Release();
            }
        }
    }

    /// <summary>Waits until <see cref="Notify"/> or the timeout; returns whether it was signalled.</summary>
    public Task<bool> WaitAsync(string schema, TimeSpan timeout, CancellationToken cancellationToken) =>
        Get(schema).WaitAsync(timeout, cancellationToken);

    private SemaphoreSlim Get(string schema) => _signals.GetOrAdd(schema, _ => new SemaphoreSlim(0, 1));
}

/// <summary>Calls <see cref="OutboxSignal.Notify"/> once outbox rows are committed (after SaveChanges, or after the explicit transaction commits).</summary>
internal sealed class OutboxSignalInterceptor(OutboxSignal signal, string schema) : ISaveChangesInterceptor, IDbTransactionInterceptor
{
    private bool _pending;

    public InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return result;
    }

    public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        NotifyIfCommitted(eventData.Context);
        return result;
    }

    public ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        NotifyIfCommitted(eventData.Context);
        return ValueTask.FromResult(result);
    }

    public void TransactionCommitted(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData) => Flush();

    public Task TransactionCommittedAsync(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        Flush();
        return Task.CompletedTask;
    }

    public void TransactionRolledBack(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData) => _pending = false;

    public Task TransactionRolledBackAsync(System.Data.Common.DbTransaction transaction, TransactionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        _pending = false;
        return Task.CompletedTask;
    }

    private void Track(DbContext? context)
    {
        if (context is not null && context.ChangeTracker.Entries<OutboxMessage>().Any(e => e.State == EntityState.Added))
        {
            _pending = true;
        }
    }

    private void NotifyIfCommitted(DbContext? context)
    {
        if (context?.Database.CurrentTransaction is null)
        {
            Flush();
        }
    }

    private void Flush()
    {
        if (_pending)
        {
            _pending = false;
            signal.Notify(schema);
        }
    }
}

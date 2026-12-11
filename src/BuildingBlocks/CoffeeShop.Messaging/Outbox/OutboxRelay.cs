using System.Text.Json;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging.Outbox;

/// <summary>
/// Sends one module's <c>outbox_messages</c> to Kafka (plan §7.4). Each round, in one short transaction:
/// take the module's advisory lock (one replica relays a module at a time, so per-key order holds across
/// replicas) → read up to <see cref="KafkaOptions.OutboxBatchSize"/> unsent rows in publish order
/// (<c>FOR UPDATE SKIP LOCKED</c>) → produce them, keys in parallel and each key's rows in order, stopping a key at
/// its first failure → mark sent rows, count attempts and keep the error of failed ones → commit.
/// Woken by <see cref="OutboxSignal"/> when this process commits outbox rows, else polls every
/// <see cref="KafkaOptions.OutboxPollInterval"/>. Hourly it deletes sent rows and old inbox rows.
/// </summary>
internal sealed partial class OutboxRelay(
    ModuleDbContext module,
    IServiceScopeFactory scopes,
    IKafkaProducer producer,
    OutboxSignal signal,
    TimeProvider clock,
    IOptions<KafkaOptions> options,
    ILogger<OutboxRelay> logger)
{
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan StatsInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan HousekeepingInterval = TimeSpan.FromHours(1);

    private DateTimeOffset _nextStats = DateTimeOffset.MinValue;
    private DateTimeOffset _nextHousekeeping = DateTimeOffset.MinValue;

    public string Schema => module.Schema;

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        LogStarted(logger, module.Schema);
        var backoff = TimeSpan.Zero;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var round = await RelayOnceAsync(stoppingToken);
                await HousekeepAsync(stoppingToken);
                backoff = round.Failed ? Next(backoff) : TimeSpan.Zero;
                if (round.Failed)
                {
                    await Task.Delay(backoff, clock, stoppingToken);
                }
                else if (!round.Full)
                {
                    await signal.WaitAsync(module.Schema, options.Value.OutboxPollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                backoff = Next(backoff);
                LogRelayError(logger, ex, module.Schema, backoff);
                await Task.Delay(backoff, clock, stoppingToken).ContinueWith(_ => { }, TaskScheduler.Default);
            }
        }
    }

    /// <summary>One relay round. <c>Full</c>: the batch was full, go again at once.</summary>
    internal async Task<(int Sent, bool Full, bool Failed)> RelayOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lockKey = $"outbox:{module.Schema}";
        var locked = await db.Database.SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtext({lockKey})) AS \"Value\"").SingleAsync(ct);
        if (!locked)
        {
            return (0, false, false); // another replica is relaying this module
        }

        var batchSize = options.Value.OutboxBatchSize;
        var rows = await db.Set<OutboxMessage>()
            .FromSql($"SELECT * FROM outbox_messages WHERE sent_at IS NULL ORDER BY created_at, sequence LIMIT {batchSize} FOR UPDATE SKIP LOCKED")
            .ToListAsync(ct);
        if (rows.Count == 0)
        {
            return (0, false, false);
        }

        var errors = new System.Collections.Concurrent.ConcurrentDictionary<Guid, Exception>();
        var sent = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        await Task.WhenAll(rows.GroupBy(r => r.MessageKey, StringComparer.Ordinal).Select(async byKey =>
        {
            foreach (var row in byKey)
            {
                try
                {
                    var headers = JsonSerializer.Deserialize<Dictionary<string, string>>(row.Headers) ?? [];
                    await producer.ProduceAsync(new OutgoingMessage(row.Topic, row.MessageKey, row.Payload == OutboxEventPublisher.TombstonePayload ? null : row.Payload, headers), ct);
                    sent.Add(row.Id);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    errors[row.Id] = ex;
                    break; // later rows of this key wait, to keep the key's order
                }
            }
        }));

        var now = clock.GetUtcNow();
        var sentIds = sent.ToHashSet();
        foreach (var row in rows)
        {
            if (sentIds.Contains(row.Id))
            {
                row.SentAt = now;
                row.Attempts++;
            }
            else if (errors.TryGetValue(row.Id, out var error))
            {
                row.Attempts++;
                row.LastError = error.Message.Length > 1024 ? error.Message[..1024] : error.Message;
                LogSendFailed(logger, error, module.Schema, row.Id, row.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (sentIds.Count, rows.Count == batchSize, !errors.IsEmpty);
    }

    private async Task HousekeepAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (now < _nextStats)
        {
            return;
        }

        _nextStats = now + StatsInterval;
        await using var scope = scopes.CreateAsyncScope();
        var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
        if (now >= _nextHousekeeping)
        {
            _nextHousekeeping = now + HousekeepingInterval;
            var sentBefore = now - options.Value.OutboxRetention;
            var processedBefore = now - options.Value.InboxRetention;
            var deleted = await db.Database.ExecuteSqlAsync($"DELETE FROM outbox_messages WHERE sent_at < {sentBefore}", ct);
            deleted += await db.Database.ExecuteSqlAsync($"DELETE FROM processed_messages WHERE processed_at < {processedBefore}", ct);
            if (deleted > 0)
            {
                LogCleaned(logger, module.Schema, deleted);
            }
        }

        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT count(*), min(created_at) FROM outbox_messages WHERE sent_at IS NULL";
            await using var reader = await command.ExecuteReaderAsync(ct);
            await reader.ReadAsync(ct);
            MessagingTelemetry.Outbox[module.Schema] = (reader.GetInt64(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateTimeOffset>(1));
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }

    private static TimeSpan Next(TimeSpan backoff) =>
        backoff == TimeSpan.Zero ? TimeSpan.FromSeconds(1) : TimeSpan.FromTicks(Math.Min(backoff.Ticks * 2, MaxBackoff.Ticks));

    [LoggerMessage(Level = LogLevel.Information, Message = "Outbox relay for {Schema} started")]
    private static partial void LogStarted(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Outbox relay {Schema}: message {MessageId} not sent (attempt {Attempts})")]
    private static partial void LogSendFailed(ILogger logger, Exception exception, string schema, Guid messageId, int attempts);

    [LoggerMessage(Level = LogLevel.Error, Message = "Outbox relay {Schema} failed, retrying in {Backoff}")]
    private static partial void LogRelayError(ILogger logger, Exception exception, string schema, TimeSpan backoff);

    [LoggerMessage(Level = LogLevel.Information, Message = "Retention: outbox relay {Schema} deleted {Count} old outbox/inbox rows")]
    private static partial void LogCleaned(ILogger logger, string schema, int count);
}

/// <summary>Runs one <see cref="OutboxRelay"/> per module DbContext registered in the host (= per enabled module).</summary>
internal sealed class OutboxRelays(IServiceProvider services, IOptions<KafkaOptions> options) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.OutboxRelay)
        {
            return Task.CompletedTask;
        }

        var relays = services.GetServices<ModuleDbContext>()
            .DistinctBy(m => m.Schema)
            .Select(m => ActivatorUtilities.CreateInstance<OutboxRelay>(services, m));
        return Task.WhenAll(relays.Select(r => Task.Run(() => r.RunAsync(stoppingToken), stoppingToken)));
    }
}

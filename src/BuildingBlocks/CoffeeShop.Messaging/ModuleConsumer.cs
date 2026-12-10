using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>A handler subscribed by a module: consumer group (module name), event type and handler type.</summary>
internal sealed record HandlerRegistration(string ConsumerGroup, Type EventType, Type HandlerType)
{
    private readonly MethodInfo _handle = typeof(IEventHandler<>).MakeGenericType(EventType).GetMethod("HandleAsync")!;

    public EventTypeAttribute Descriptor { get; } = EventTypeRegistry.Describe(EventType);

    /// <summary>Inbox consumer name: <c>&lt;consumer group&gt;/&lt;handler&gt;</c>.</summary>
    public string ConsumerName => $"{ConsumerGroup}/{HandlerType.Name}";

    public object Deserialize(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize(payload, EventType, EventSerialization.Options)
                ?? throw new NonRetryableException($"Empty {Descriptor.Type} payload.");
        }
        catch (JsonException ex)
        {
            throw new NonRetryableException($"Invalid {Descriptor.Type} payload: {ex.Message}", ex);
        }
    }

    public async Task InvokeAsync(IServiceProvider services, object @event, MessageContext context, CancellationToken cancellationToken)
    {
        var handler = services.GetService(HandlerType) ?? ActivatorUtilities.CreateInstance(services, HandlerType);
        try
        {
            await (Task)_handle.Invoke(handler, [@event, context, cancellationToken])!;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
        }
    }
}

/// <summary>
/// One Kafka consumer per module (consumer group = module name), subscribed to every topic the module has handlers
/// for plus <c>platform.retry.v1</c> — exactly what a separate service would run.
/// </summary>
/// <remarks>
/// Per message: read <c>ce_type</c>; no handler → commit and skip. Otherwise deserialize (invalid JSON → DLQ), run the
/// handler in its own DI scope through the inbox (<see cref="Outbox.Inbox"/>); on failure retry in process after 200 ms, 1 s and 5 s. Still failing → the retry topic with
/// <c>x-not-before</c> (1, 5, 15 min), then the DLQ. <see cref="NonRetryableException"/> → DLQ at once. The offset is
/// committed only after the handler (and its DB transaction) succeeded or the message was handed to retry/DLQ.
/// Retry-topic messages for other groups are skipped; ones not yet due pause the partition until due.
/// </remarks>
internal sealed partial class ModuleConsumer(
    string consumerGroup,
    IReadOnlyList<HandlerRegistration> handlers,
    IServiceScopeFactory scopeFactory,
    KafkaClientFactory clients,
    IKafkaProducer producer,
    TimeProvider clock,
    ILogger<ModuleConsumer> logger) : BackgroundService
{
    private const int MaxErrorLength = 1024;

    private readonly Dictionary<string, HandlerRegistration> _byType = handlers.ToDictionary(h => h.Descriptor.Type, StringComparer.Ordinal);
    private readonly Dictionary<TopicPartition, DateTimeOffset> _paused = [];
    private readonly ConsumerLag _lag = new(clock);

    public string ConsumerGroup => consumerGroup;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => ConsumeLoop(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task ConsumeLoop(CancellationToken stoppingToken)
    {
        var topics = handlers.Select(h => h.Descriptor.Topic).Append(RetryHeaders.RetryTopic).Distinct(StringComparer.Ordinal).ToList();
        MessagingTelemetry.Consumers[consumerGroup] = _lag;
        while (!stoppingToken.IsCancellationRequested)
        {
            var watch = new GroupMembershipWatch(clients.Options.ConsumerRejoinTimeout, clock);
            using var consumer = CreateConsumer(watch);
            consumer.Subscribe(topics);
            LogSubscribed(logger, consumerGroup, string.Join(", ", topics));

            var stalled = await RunAsync(consumer, watch, stoppingToken);
            if (stalled)
            {
                // Out of the group too long: leave what is left of the membership and join again with a new client.
                LogRejoinStalled(logger, consumerGroup, watch.State, clients.Options.ConsumerRejoinTimeout);
                MessagingTelemetry.ConsumerRestarts.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
                _paused.Clear(); // the new client starts from the committed offsets and pauses again what is not due
            }
            else
            {
                // A clean stop is not lag; a loop that died keeps its entry, so its lag grows until the host restarts.
                MessagingTelemetry.Consumers.TryRemove(consumerGroup, out _);
            }

            try
            {
                consumer.Close();
            }
            catch (KafkaException ex) when (stalled)
            {
                LogKafkaError(logger, ex, consumerGroup);
            }
        }
    }

    private IConsumer<string, string> CreateConsumer(GroupMembershipWatch watch) =>
        clients.CreateConsumer(
            new ConsumerConfig
            {
                GroupId = consumerGroup,
                ClientId = clients.ClientId(consumerGroup),
                AutoOffsetReset = AutoOffsetReset.Earliest,
                EnableAutoCommit = false,
                AllowAutoCreateTopics = false,
                PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky,
                SessionTimeoutMs = 30_000,
                MaxPollIntervalMs = 300_000,
                StatisticsIntervalMs = 10_000, // feeds the membership watch; served on this thread by Consume
            },
            onRevoked: (_, partitions) => partitions.ForEach(p =>
            {
                _paused.Remove(p);
                _lag.Forget(p);
            }),
            onStatistics: watch.Observe);

    /// <summary>Consumes until the host stops (false) or the consumer has been out of its group too long (true).</summary>
    private async Task<bool> RunAsync(IConsumer<string, string> consumer, GroupMembershipWatch watch, CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (watch.Stalled)
            {
                return true;
            }

            try
            {
                ResumeDuePartitions(consumer);
                var result = consumer.Consume(TimeSpan.FromMilliseconds(500));
                _lag.Polled(); // only a poll that worked: a group that cannot fetch (auth, broker down) lags
                if (result is null)
                {
                    _lag.Idle();
                    continue;
                }

                if (result.IsPartitionEOF)
                {
                    _lag.Forget(result.TopicPartition);
                    continue;
                }

                if (await ProcessAsync(consumer, result, stoppingToken))
                {
                    consumer.Commit(result);
                    _lag.Consumed(result.TopicPartition, result.Offset.Value, consumer.GetWatermarkOffsets(result.TopicPartition).High.Value);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (ConsumeException ex) when (ex.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                LogWaitingForTopic(logger, consumerGroup, ex.Error.Reason);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (KafkaException ex)
            {
                // Broker or producer trouble (retry/DLQ publish failed): the offset was not committed, so the
                // message comes again. Back off instead of crash-looping.
                LogKafkaError(logger, ex, consumerGroup);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        return false;
    }

    /// <summary>Returns whether to commit the offset.</summary>
    private async Task<bool> ProcessAsync(IConsumer<string, string> consumer, ConsumeResult<string, string> result, CancellationToken ct)
    {
        var headers = result.Message.Headers;
        var attempt = 1;
        var originTopic = result.Topic;
        if (result.Topic == RetryHeaders.RetryTopic)
        {
            if (Header(headers, RetryHeaders.TargetGroup) != consumerGroup)
            {
                return true;
            }

            if (DateTimeOffset.TryParse(Header(headers, RetryHeaders.NotBefore), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var notBefore)
                && notBefore > clock.GetUtcNow())
            {
                // Not due yet: pause this partition and read the message again once it is due.
                consumer.Pause([result.TopicPartition]);
                consumer.Seek(result.TopicPartitionOffset);
                _paused[result.TopicPartition] = notBefore;
                _lag.Forget(result.TopicPartition);
                return false;
            }

            attempt = int.TryParse(Header(headers, RetryHeaders.Attempt), CultureInfo.InvariantCulture, out var a) ? a : 2;
            originTopic = Header(headers, RetryHeaders.OriginTopic) ?? originTopic;
        }

        if (result.Message.Value is null)
        {
            return true; // a tombstone on a compacted topic: no event to handle
        }

        if (Header(headers, EventHeaders.Type) is not { } type || !_byType.TryGetValue(type, out var handler))
        {
            return true; // a topic carries several event types; this module does not handle this one
        }

        var context = ContextOf(result, type, originTopic, attempt);
        using var activity = StartActivity(result, originTopic, context);
        try
        {
            var @event = handler.Deserialize(result.Message.Value);
            await HandleWithRetriesAsync(handler, @event, context, ct);
            MessagingTelemetry.Consumed.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
        }
        catch (NonRetryableException ex)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            await SendAsync(RetryHeaders.DeadLetterTopic, result, originTopic, attempt, ex, notBefore: null, ct);
            MessagingTelemetry.DeadLettered.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
            LogDeadLettered(logger, ex, consumerGroup, context.MessageId, type);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            var round = attempt - 1;
            if (round < clients.Options.RetryTopicDelays.Length)
            {
                var notBefore = clock.GetUtcNow() + clients.Options.RetryTopicDelays[round];
                await SendAsync(RetryHeaders.RetryTopic, result, originTopic, attempt + 1, ex, notBefore, ct);
                MessagingTelemetry.Retried.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
                LogRetryScheduled(logger, ex, consumerGroup, context.MessageId, attempt + 1, notBefore);
            }
            else
            {
                await SendAsync(RetryHeaders.DeadLetterTopic, result, originTopic, attempt, ex, notBefore: null, ct);
                MessagingTelemetry.DeadLettered.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
                LogDeadLettered(logger, ex, consumerGroup, context.MessageId, type);
            }
        }

        return true;
    }

    private async Task HandleWithRetriesAsync(HandlerRegistration handler, object @event, MessageContext context, CancellationToken ct)
    {
        var delays = clients.Options.HandlerRetryDelays;
        for (var i = 0; ; i++)
        {
            var started = Stopwatch.GetTimestamp();
            try
            {
                if (!await Outbox.Inbox.RunAsync(scopeFactory, handler, @event, context, clock, ct))
                {
                    LogDuplicate(logger, consumerGroup, context.MessageId);
                }

                return;
            }
            catch (Exception ex) when (ex is not NonRetryableException && ex is not OperationCanceledException && i < delays.Length)
            {
                MessagingTelemetry.Failures.Add(1, Tag("messaging.consumer.group.name", consumerGroup));
                LogHandlerAttemptFailed(logger, ex, consumerGroup, context.MessageId, i + 1);
                await Task.Delay(delays[i], clock, ct);
            }
            finally
            {
                MessagingTelemetry.HandlerDuration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds, Tag("messaging.consumer.group.name", consumerGroup));
            }
        }
    }

    private Task SendAsync(
        string topic, ConsumeResult<string, string> result, string originTopic, int attempt, Exception error, DateTimeOffset? notBefore, CancellationToken ct)
    {
        var headers = result.Message.Headers
            .Where(h => !h.Key.StartsWith("x-", StringComparison.Ordinal))
            .GroupBy(h => h.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Encoding.UTF8.GetString(g.Last().GetValueBytes()), StringComparer.Ordinal);
        var isRetry = result.Topic == RetryHeaders.RetryTopic;
        headers[RetryHeaders.OriginTopic] = originTopic;
        headers[RetryHeaders.OriginPartition] = isRetry ? Header(result.Message.Headers, RetryHeaders.OriginPartition) ?? "" : result.Partition.Value.ToString(CultureInfo.InvariantCulture);
        headers[RetryHeaders.OriginOffset] = isRetry ? Header(result.Message.Headers, RetryHeaders.OriginOffset) ?? "" : result.Offset.Value.ToString(CultureInfo.InvariantCulture);
        headers[RetryHeaders.TargetGroup] = consumerGroup;
        headers[RetryHeaders.Attempt] = attempt.ToString(CultureInfo.InvariantCulture);
        headers[RetryHeaders.ErrorType] = error.GetType().FullName ?? error.GetType().Name;
        headers[RetryHeaders.ErrorMessage] = error.Message.Length > MaxErrorLength ? error.Message[..MaxErrorLength] : error.Message;
        if (notBefore is { } due)
        {
            headers[RetryHeaders.NotBefore] = due.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
        }

        return producer.ProduceAsync(new OutgoingMessage(topic, result.Message.Key, result.Message.Value, headers), ct);
    }

    private void ResumeDuePartitions(IConsumer<string, string> consumer)
    {
        if (_paused.Count == 0)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var due = _paused.Where(p => p.Value <= now).Select(p => p.Key).ToList();
        if (due.Count > 0)
        {
            consumer.Resume(due);
            due.ForEach(p => _paused.Remove(p));
        }
    }

    private static MessageContext ContextOf(ConsumeResult<string, string> result, string type, string topic, int attempt)
    {
        var headers = result.Message.Headers;
        return new MessageContext(
            Guid.TryParse(Header(headers, EventHeaders.Id), out var id) ? id : Guid.Empty,
            type,
            topic,
            result.Message.Key,
            Guid.TryParse(Header(headers, EventHeaders.StoreId), out var store) ? store : Guid.Empty,
            Header(headers, EventHeaders.CorrelationId),
            Guid.TryParse(Header(headers, EventHeaders.CausationId), out var cause) ? cause : null,
            attempt,
            DateTimeOffset.TryParse(Header(headers, EventHeaders.Time), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : result.Message.Timestamp.UtcDateTime);
    }

    private Activity? StartActivity(ConsumeResult<string, string> result, string topic, MessageContext context)
    {
        ActivityContext.TryParse(Header(result.Message.Headers, EventHeaders.TraceParent), Header(result.Message.Headers, EventHeaders.TraceState), out var parent);
        var activity = MessagingTelemetry.Source.StartActivity(
            $"{topic} process", ActivityKind.Consumer, parent, links: parent == default ? null : [new ActivityLink(parent)]);
        activity?.SetTag("messaging.system", "kafka");
        activity?.SetTag("messaging.destination.name", topic);
        activity?.SetTag("messaging.consumer.group.name", consumerGroup);
        activity?.SetTag("messaging.kafka.consumer.group", consumerGroup);
        activity?.SetTag("messaging.message.id", context.MessageId.ToString());
        activity?.SetTag("messaging.kafka.message.key", context.Key);
        activity?.SetTag("module", consumerGroup);
        activity?.SetTag("coffeeshop.event_type", context.Type);
        activity?.SetTag("coffeeshop.attempt", context.Attempt);
        return activity;
    }

    private static string? Header(Headers headers, string name) =>
        headers.TryGetLastBytes(name, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;

    private static KeyValuePair<string, object?> Tag(string key, object? value) => new(key, value);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Consumer group {Group}: message {MessageId} already processed, skipped")]
    private static partial void LogDuplicate(ILogger logger, string group, Guid messageId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Consumer group {Group} subscribed to {Topics}")]
    private static partial void LogSubscribed(ILogger logger, string group, string topics);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group}: out of the group ({State}) for {Timeout} with a broker up; creating the consumer again")]
    private static partial void LogRejoinStalled(ILogger logger, string group, string state, TimeSpan timeout);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group}: topic missing ({Reason}), waiting")]
    private static partial void LogWaitingForTopic(ILogger logger, string group, string reason);

    [LoggerMessage(Level = LogLevel.Error, Message = "Consumer group {Group}: Kafka error, backing off")]
    private static partial void LogKafkaError(ILogger logger, Exception exception, string group);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group}: message {MessageId} failed (attempt {Attempt} in process)")]
    private static partial void LogHandlerAttemptFailed(ILogger logger, Exception exception, string group, Guid messageId, int attempt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Consumer group {Group}: message {MessageId} sent to the retry topic (attempt {Attempt} not before {NotBefore})")]
    private static partial void LogRetryScheduled(ILogger logger, Exception exception, string group, Guid messageId, int attempt, DateTimeOffset notBefore);

    [LoggerMessage(Level = LogLevel.Error, Message = "Consumer group {Group}: message {MessageId} ({Type}) sent to the dead-letter topic")]
    private static partial void LogDeadLettered(ILogger logger, Exception exception, string group, Guid messageId, string type);
}

/// <summary>Starts one <see cref="ModuleConsumer"/> per consumer group that has handlers.</summary>
internal sealed class ModuleConsumers(
    IEnumerable<HandlerRegistration> registrations, IServiceProvider services, IOptions<KafkaOptions> options) : IHostedService, IDisposable
{
    private readonly List<ModuleConsumer> _consumers = !options.Value.Consumers ? [] : [.. registrations
        .GroupBy(r => r.ConsumerGroup, StringComparer.Ordinal)
        .Select(g => ActivatorUtilities.CreateInstance<ModuleConsumer>(services, g.Key, (IReadOnlyList<HandlerRegistration>)[.. g]))];

    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_consumers.Select(c => c.StartAsync(cancellationToken)));

    public Task StopAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_consumers.Select(c => c.StopAsync(cancellationToken)));

    /// <summary>Cancels consumers that were never stopped (a host disposed without <c>StopAsync</c>).</summary>
    public void Dispose() => _consumers.ForEach(c => c.Dispose());
}

/// <summary>Which consumer group handles which event types (for diagnostics and tests).</summary>
public sealed class ConsumerTopology
{
    internal ConsumerTopology(IEnumerable<HandlerRegistration> registrations) =>
        Groups = registrations
            .GroupBy(r => r.ConsumerGroup, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)[.. g.Select(r => r.Descriptor.Type)], StringComparer.Ordinal);

    /// <summary>Consumer group → <c>ce_type</c>s it handles.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Groups { get; }
}

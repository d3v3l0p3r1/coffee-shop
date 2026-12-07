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
    public EventTypeAttribute Descriptor { get; } = EventTypeRegistry.Describe(EventType);

    public Task InvokeAsync(IServiceProvider services, string payload, CancellationToken cancellationToken)
    {
        var @event = JsonSerializer.Deserialize(payload, EventType, EventSerialization.Options)
            ?? throw new InvalidOperationException($"Empty {Descriptor.Type} message.");
        var handler = services.GetRequiredService(HandlerType);
        var method = typeof(IEventHandler<>).MakeGenericType(EventType).GetMethod(nameof(IEventHandler<IntegrationEvent>.HandleAsync))!;
        return (Task)method.Invoke(handler, [@event, cancellationToken])!;
    }
}

/// <summary>
/// One Kafka consumer for one module (consumer group = module name), subscribed to every topic the module has
/// handlers for. A message is dispatched by its <c>ce_type</c> header; types without a handler are skipped and
/// committed. Offsets are committed only after the handler succeeds, so delivery is at-least-once and handlers
/// must be idempotent. T08 adds retry/DLQ, T09 the inbox.
/// </summary>
internal sealed partial class ModuleConsumer(
    string consumerGroup,
    IReadOnlyList<HandlerRegistration> handlers,
    IServiceScopeFactory scopeFactory,
    IOptions<KafkaOptions> options,
    ILogger<ModuleConsumer> logger) : BackgroundService
{
    private readonly Dictionary<string, HandlerRegistration> _byType =
        handlers.ToDictionary(h => h.Descriptor.Type, StringComparer.Ordinal);

    public string ConsumerGroup => consumerGroup;

    public IReadOnlyCollection<HandlerRegistration> Handlers => handlers;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Factory.StartNew(() => ConsumeLoop(stoppingToken), stoppingToken, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

    private async Task ConsumeLoop(CancellationToken stoppingToken)
    {
        var topics = handlers.Select(h => h.Descriptor.Topic).Distinct(StringComparer.Ordinal).ToList();
        var config = new ConsumerConfig
        {
            GroupId = consumerGroup,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            AllowAutoCreateTopics = false,
        };
        options.Value.Apply(config);

        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe(topics);
        LogSubscribed(logger, consumerGroup, string.Join(", ", topics));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = consumer.Consume(stoppingToken);
                if (result.Message.Headers.TryGetLastBytes(EventHeaders.Type, out var typeBytes)
                    && _byType.TryGetValue(Encoding.UTF8.GetString(typeBytes), out var handler))
                {
                    await using var scope = scopeFactory.CreateAsyncScope();
                    await handler.InvokeAsync(scope.ServiceProvider, result.Message.Value, stoppingToken);
                }

                consumer.Commit(result);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (ConsumeException ex) when (ex.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                LogWaitingForTopic(logger, consumerGroup);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (Exception ex)
            {
                // T08 replaces this with in-process retries, the retry topic and the DLQ.
                LogHandlerFailed(logger, ex, consumerGroup);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        consumer.Close();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Consumer group {Group} subscribed to {Topics}")]
    private static partial void LogSubscribed(ILogger logger, string group, string topics);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Consumer group {Group}: topic does not exist yet, waiting")]
    private static partial void LogWaitingForTopic(ILogger logger, string group);

    [LoggerMessage(Level = LogLevel.Error, Message = "Consumer group {Group}: handler failed, retrying")]
    private static partial void LogHandlerFailed(ILogger logger, Exception exception, string group);
}

/// <summary>Starts one <see cref="ModuleConsumer"/> per consumer group that has handlers.</summary>
internal sealed class ModuleConsumers(IEnumerable<HandlerRegistration> registrations, IServiceProvider services) : IHostedService
{
    private readonly List<ModuleConsumer> _consumers = [.. registrations
        .GroupBy(r => r.ConsumerGroup, StringComparer.Ordinal)
        .Select(g => ActivatorUtilities.CreateInstance<ModuleConsumer>(services, g.Key, (IReadOnlyList<HandlerRegistration>)[.. g]))];

    public IReadOnlyList<ModuleConsumer> Consumers => _consumers;

    public Task StartAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_consumers.Select(c => c.StartAsync(cancellationToken)));

    public Task StopAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_consumers.Select(c => c.StopAsync(cancellationToken)));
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

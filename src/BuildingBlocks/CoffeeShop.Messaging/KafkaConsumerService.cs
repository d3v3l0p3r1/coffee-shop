using System.Text.Json;
using CoffeeShop.Contracts;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>
/// Consumes one topic in the consumer group <paramref name="groupId"/> (the module name) and dispatches
/// each message to <typeparamref name="THandler"/>. Offsets are committed only after the handler succeeds,
/// so delivery is at-least-once: handlers must be idempotent. Replaced by the module consumer host in T08.
/// </summary>
internal sealed class KafkaConsumerService<TEvent, THandler>(
    string groupId,
    IServiceScopeFactory scopeFactory,
    IOptions<KafkaOptions> options,
    ILogger<KafkaConsumerService<TEvent, THandler>> logger) : BackgroundService
    where TEvent : IntegrationEvent
    where THandler : class, IEventHandler<TEvent>
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => ConsumeLoop(stoppingToken), stoppingToken);

    private async Task ConsumeLoop(CancellationToken stoppingToken)
    {
        var topic = EventSerializer.TopicFor(typeof(TEvent));
        var config = new ConsumerConfig
        {
            GroupId = groupId,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            AllowAutoCreateTopics = true,
        };
        options.Value.Apply(config);

        using var consumer = new ConsumerBuilder<string, string>(config).Build();
        consumer.Subscribe(topic);
        logger.LogInformation("Subscribed to {Topic} as {GroupId}", topic, config.GroupId);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var result = consumer.Consume(stoppingToken);
                var @event = JsonSerializer.Deserialize<TEvent>(result.Message.Value, EventSerializer.Options)
                    ?? throw new InvalidOperationException($"Empty message on {topic}");

                await using var scope = scopeFactory.CreateAsyncScope();
                var handler = scope.ServiceProvider.GetRequiredService<THandler>();
                await handler.HandleAsync(@event, stoppingToken);

                consumer.Commit(result);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (ConsumeException ex) when (ex.Error.Code == ErrorCode.UnknownTopicOrPart)
            {
                logger.LogDebug("Topic {Topic} does not exist yet, waiting", topic);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
            catch (Exception ex)
            {
                // TODO: route poison messages to a dead-letter topic instead of retrying forever.
                logger.LogError(ex, "Failed to handle message from {Topic}, retrying", topic);
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }

        consumer.Close();
    }
}

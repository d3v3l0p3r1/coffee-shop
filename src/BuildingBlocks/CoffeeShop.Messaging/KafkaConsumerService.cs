using System.Text.Json;
using CoffeeShop.Contracts;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Messaging;

/// <summary>
/// Consumes one topic and dispatches each message to <see cref="IEventHandler{TEvent}"/>.
/// Offsets are committed only after the handler succeeds, so delivery is at-least-once:
/// handlers must be idempotent.
/// </summary>
internal sealed class KafkaConsumerService<TEvent>(
    IServiceScopeFactory scopeFactory,
    IOptions<KafkaOptions> options,
    IHostEnvironment environment,
    ILogger<KafkaConsumerService<TEvent>> logger) : BackgroundService
    where TEvent : IntegrationEvent
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => ConsumeLoop(stoppingToken), stoppingToken);

    private async Task ConsumeLoop(CancellationToken stoppingToken)
    {
        var topic = EventSerializer.TopicFor(typeof(TEvent));
        var config = new ConsumerConfig
        {
            GroupId = options.Value.GroupId ?? environment.ApplicationName,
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
                var handler = scope.ServiceProvider.GetRequiredService<IEventHandler<TEvent>>();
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

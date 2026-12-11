using CoffeeShop.Messaging.Outbox;
using CoffeeShop.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Messaging;

public static class MessagingExtensions
{
    /// <summary>
    /// Host, once: Kafka options (section <c>Kafka</c>; <c>ConnectionStrings:kafka</c> from Aspire wins for the brokers),
    /// authentication, the producer, the publisher, the Kafka readiness check and the development topic initializer.
    /// </summary>
    public static IHostApplicationBuilder AddKafkaMessaging(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var configuration = builder.Configuration;
        var services = builder.Services;

        services.Configure<KafkaOptions>(configuration.GetSection(KafkaOptions.SectionName));
        services.PostConfigure<KafkaOptions>(o =>
        {
            if (configuration.GetConnectionString("kafka") is { Length: > 0 } fromAspire)
            {
                o.BootstrapServers = fromAspire;
            }

            if (o.HandlerRetryDelays.Length == 0)
            {
                o.HandlerRetryDelays = KafkaOptions.DefaultHandlerRetryDelays;
            }

            if (o.RetryTopicDelays.Length == 0)
            {
                o.RetryTopicDelays = KafkaOptions.DefaultRetryTopicDelays;
            }
        });
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<KafkaClientFactory>();
        services.TryAddSingleton<IKafkaProducer, KafkaProducer>();
        services.TryAddScoped<MessageContextAccessor>();
        services.TryAddSingleton<OutboxSignal>();
        services.TryAddScoped<IEventPublisher, OutboxEventPublisher>();
        services.TryAddSingleton<ISnapshotReader, KafkaSnapshotReader>();
        services.AddHostedService<OutboxRelays>();
        services.TryAddSingleton(sp => new DeadLetterReplayer(
            sp.GetRequiredService<KafkaClientFactory>(), sp.GetRequiredService<IKafkaProducer>(), sp.GetRequiredService<ILogger<DeadLetterReplayer>>()));
        services.TryAddSingleton(sp => new ConsumerGroupRewinder(
            sp.GetRequiredService<KafkaClientFactory>(), sp.GetServices<HandlerRegistration>(), sp.GetRequiredService<ILogger<ConsumerGroupRewinder>>()));
        services.AddHostedService<KafkaTopicInitializer>();
        services.TryAddSingleton<KafkaHealthCheck>();
        services.TryAddSingleton(sp => new ConsumerTopology(sp.GetServices<HandlerRegistration>()));
        services.AddHealthChecks().AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"]);
        return builder;
    }

    /// <summary>
    /// Module: one Kafka consumer with consumer group <paramref name="consumerGroup"/> (the module name) for all the
    /// module's handlers. Two modules that handle the same event each receive every message and keep their own
    /// offsets, exactly as two separate services would.
    /// </summary>
    public static IHostApplicationBuilder AddModuleConsumer(this IHostApplicationBuilder builder, string consumerGroup, Action<ModuleConsumerBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerGroup);
        ArgumentNullException.ThrowIfNull(configure);
        configure(new ModuleConsumerBuilder(builder.Services, consumerGroup));
        builder.Services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ModuleConsumers>());
        return builder;
    }
}

/// <summary>Registers the event handlers of one module's consumer.</summary>
public sealed class ModuleConsumerBuilder
{
    private readonly IServiceCollection _services;
    private readonly string _consumerGroup;

    internal ModuleConsumerBuilder(IServiceCollection services, string consumerGroup)
    {
        _services = services;
        _consumerGroup = consumerGroup;
    }

    /// <summary>Handles <typeparamref name="TEvent"/> (topic from its <see cref="EventTypeAttribute"/>) with <typeparamref name="THandler"/>.</summary>
    public ModuleConsumerBuilder AddEventHandler<TEvent, THandler>()
        where TEvent : IntegrationEvent
        where THandler : class, IEventHandler<TEvent>
    {
        _ = EventTypeRegistry.Describe(typeof(TEvent)); // fail at startup when the contract has no [EventType]
        _services.AddScoped<THandler>();
        _services.AddSingleton(new HandlerRegistration(_consumerGroup, typeof(TEvent), typeof(THandler)));
        return this;
    }
}

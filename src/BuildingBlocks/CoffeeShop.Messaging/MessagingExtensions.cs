using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Messaging;

public static class MessagingExtensions
{
    /// <summary>
    /// Registers the Kafka publisher (bound to the "Kafka" section, with <c>ConnectionStrings:kafka</c> from Aspire
    /// as bootstrap servers when present), the Kafka readiness check and the development topic initializer.
    /// Called once by the host.
    /// </summary>
    public static IServiceCollection AddKafkaMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<KafkaOptions>(configuration.GetSection(KafkaOptions.SectionName));
        services.PostConfigure<KafkaOptions>(o =>
        {
            if (configuration.GetConnectionString("kafka") is { Length: > 0 } fromAspire)
            {
                o.BootstrapServers = fromAspire;
            }
        });
        services.TryAddSingleton<IEventPublisher, KafkaEventPublisher>();
        services.AddHostedService<KafkaTopicInitializer>();
        services.TryAddSingleton<KafkaHealthCheck>();
        services.TryAddSingleton(sp => new ConsumerTopology(sp.GetServices<HandlerRegistration>()));
        services.AddHealthChecks().AddCheck<KafkaHealthCheck>("kafka", tags: ["ready"]);
        return services;
    }

    /// <summary>
    /// Subscribes <typeparamref name="THandler"/> to the topic of <typeparamref name="TEvent"/> in the consumer
    /// group <paramref name="consumerGroup"/>. Each module uses its own name as consumer group, so two modules
    /// that handle the same event each receive every message, exactly as two separate services would.
    /// </summary>
    public static IServiceCollection AddEventHandler<TEvent, THandler>(this IServiceCollection services, string consumerGroup)
        where TEvent : IntegrationEvent
        where THandler : class, IEventHandler<TEvent>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(consumerGroup);
        _ = EventTypeRegistry.Describe(typeof(TEvent)); // fail at startup when the contract has no [EventType]
        services.AddScoped<THandler>();
        services.AddSingleton(new HandlerRegistration(consumerGroup, typeof(TEvent), typeof(THandler)));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ModuleConsumers>());
        return services;
    }
}

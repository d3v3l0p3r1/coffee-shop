using CoffeeShop.Contracts;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Messaging;

public static class MessagingExtensions
{
    /// <summary>Registers the Kafka publisher, bound to the "Kafka" configuration section. Called once by the host.</summary>
    public static IServiceCollection AddKafkaMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<KafkaOptions>(configuration.GetSection(KafkaOptions.SectionName));
        services.TryAddSingleton<IEventPublisher, KafkaEventPublisher>();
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
        services.AddScoped<THandler>();
        services.AddSingleton<IHostedService>(sp =>
            ActivatorUtilities.CreateInstance<KafkaConsumerService<TEvent, THandler>>(sp, consumerGroup));
        return services;
    }
}

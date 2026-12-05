using CoffeeShop.Contracts;

namespace CoffeeShop.Messaging;

public interface IEventPublisher
{
    /// <summary>Publishes the event to its topic. <paramref name="key"/> keeps related events in order on one partition.</summary>
    Task PublishAsync<TEvent>(string key, TEvent @event, CancellationToken cancellationToken = default)
        where TEvent : IntegrationEvent;
}

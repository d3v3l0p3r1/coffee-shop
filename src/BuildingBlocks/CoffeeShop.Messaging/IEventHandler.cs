using CoffeeShop.Contracts;

namespace CoffeeShop.Messaging;

/// <summary>Handles one integration event type. Resolved in its own DI scope per message.</summary>
public interface IEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    Task HandleAsync(TEvent @event, CancellationToken cancellationToken);
}

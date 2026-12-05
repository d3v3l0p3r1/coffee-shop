namespace CoffeeShop.Contracts;

/// <summary>Base type for every event that crosses a service boundary over Kafka.</summary>
public abstract record IntegrationEvent
{
    public Guid EventId { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
}

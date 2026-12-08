namespace CoffeeShop.Messaging;

/// <summary>
/// Handles one integration event type. Resolved in its own DI scope per message, inside the owning module.
/// Delivery is at-least-once: a handler must be idempotent (T09's inbox makes the effect happen once).
/// </summary>
public interface IEventHandler<in TEvent> where TEvent : IntegrationEvent
{
    Task HandleAsync(TEvent @event, MessageContext context, CancellationToken cancellationToken);
}

/// <summary>Envelope of the message being handled.</summary>
/// <param name="MessageId"><c>ce_id</c>, UUIDv7; the inbox key.</param>
/// <param name="Type"><c>ce_type</c>.</param>
/// <param name="Topic">Topic it was read from (the origin topic for a retried message).</param>
/// <param name="Key">Kafka key.</param>
/// <param name="StoreId">Store of the event.</param>
/// <param name="CorrelationId">Business flow id, e.g. the order id.</param>
/// <param name="CausationId"><c>ce_id</c> of the message that caused this one.</param>
/// <param name="Attempt">1 for the first delivery, +1 per retry-topic round.</param>
/// <param name="OccurredAt"><c>ce_time</c>.</param>
public sealed record MessageContext(
    Guid MessageId, string Type, string Topic, string Key, Guid StoreId,
    string? CorrelationId, Guid? CausationId, int Attempt, DateTimeOffset OccurredAt);

/// <summary>The message handled in the current DI scope (null outside a handler). Used by the outbox for causation ids.</summary>
public sealed class MessageContextAccessor
{
    public MessageContext? Current { get; set; }
}

/// <summary>
/// Throw from a handler when retrying cannot help (invalid data, unknown version). The message goes straight to
/// the dead-letter topic instead of being retried.
/// </summary>
public sealed class NonRetryableException : Exception
{
    public NonRetryableException()
    {
    }

    public NonRetryableException(string message) : base(message)
    {
    }

    public NonRetryableException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

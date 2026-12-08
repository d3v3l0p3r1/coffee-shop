using System.Text.Json;
using CoffeeShop.Messaging.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Messaging.Testing;

/// <summary>
/// The idempotency test every handler needs (plan §13): deliver the same message twice through the real inbox
/// pipeline and check that the second delivery changes nothing.
/// </summary>
public static class HandlerHarness
{
    /// <summary>
    /// Delivers <paramref name="event"/> twice with the same <see cref="MessageContext"/> to <typeparamref name="THandler"/>
    /// of <paramref name="consumerGroup"/> (the module name; its DbContext holds the inbox). <paramref name="snapshot"/>
    /// reads the state the handler changes, in a fresh scope; it must be identical after both deliveries.
    /// </summary>
    /// <returns>The snapshot after the first delivery.</returns>
    public static async Task<object?> DeliverTwiceAsync<TEvent, THandler>(
        IServiceProvider services,
        string consumerGroup,
        TEvent @event,
        Func<IServiceProvider, Task<object?>> snapshot,
        MessageContext? context = null,
        CancellationToken ct = default)
        where TEvent : IntegrationEvent
        where THandler : class, IEventHandler<TEvent>
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(@event);
        ArgumentNullException.ThrowIfNull(snapshot);
        var registration = new HandlerRegistration(consumerGroup, typeof(TEvent), typeof(THandler));
        context ??= new MessageContext(
            Guid.CreateVersion7(), registration.Descriptor.Type, registration.Descriptor.Topic, Key: "harness", @event.StoreId,
            CorrelationId: null, CausationId: null, Attempt: 1, @event.OccurredAt);
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var clock = services.GetService<TimeProvider>() ?? TimeProvider.System;

        if (!await Inbox.RunAsync(scopes, registration, @event, context, clock, ct))
        {
            throw new MessagingAssertionException($"Message {context.MessageId} was already in the inbox of '{consumerGroup}' before the first delivery.");
        }

        var first = await TakeAsync(scopes, snapshot);
        var handledAgain = await Inbox.RunAsync(scopes, registration, @event, context, clock, ct);
        var second = await TakeAsync(scopes, snapshot);
        if (handledAgain)
        {
            throw new MessagingAssertionException(
                $"The second delivery of {context.MessageId} ran {typeof(THandler).Name} again: '{consumerGroup}' has no module DbContext, so there is no inbox.");
        }

        if (first.Json != second.Json)
        {
            throw new MessagingAssertionException($"State changed on the second delivery.\nFirst:  {first.Json}\nSecond: {second.Json}");
        }

        return first.Value;
    }

    private static async Task<(object? Value, string Json)> TakeAsync(IServiceScopeFactory scopes, Func<IServiceProvider, Task<object?>> snapshot)
    {
        await using var scope = scopes.CreateAsyncScope();
        var value = await snapshot(scope.ServiceProvider);
        return (value, JsonSerializer.Serialize(value));
    }
}

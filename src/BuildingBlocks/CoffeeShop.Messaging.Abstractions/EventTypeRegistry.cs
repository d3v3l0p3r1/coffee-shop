using System.Reflection;

namespace CoffeeShop.Messaging;

/// <summary>Maps <c>ce_type</c> ↔ CLR type, built by reflection over the given assemblies.</summary>
public sealed class EventTypeRegistry
{
    private readonly Dictionary<string, Type> _byName;
    private readonly Dictionary<Type, EventTypeAttribute> _byType;

    /// <summary>Scans <paramref name="assemblies"/> for <see cref="EventTypeAttribute"/>. Throws on a duplicate type name.</summary>
    public EventTypeRegistry(IEnumerable<Assembly> assemblies)
    {
        ArgumentNullException.ThrowIfNull(assemblies);
        _byName = new Dictionary<string, Type>(StringComparer.Ordinal);
        _byType = [];
        foreach (var type in assemblies.Distinct().SelectMany(a => a.GetTypes()))
        {
            if (type.GetCustomAttribute<EventTypeAttribute>() is not { } attribute)
            {
                continue;
            }

            if (!typeof(IntegrationEvent).IsAssignableFrom(type))
            {
                throw new InvalidOperationException($"{type.FullName} has [EventType] but does not derive from {nameof(IntegrationEvent)}.");
            }

            if (!_byName.TryAdd(attribute.Type, type))
            {
                throw new InvalidOperationException($"Event type '{attribute.Type}' is used by both {_byName[attribute.Type].FullName} and {type.FullName}.");
            }

            _byType[type] = attribute;
        }
    }

    /// <summary>All registered event CLR types.</summary>
    public IReadOnlyCollection<Type> Types => _byType.Keys;

    /// <summary>The CLR type for a <c>ce_type</c>, or <see langword="null"/>.</summary>
    public Type? Resolve(string eventType) => _byName.GetValueOrDefault(eventType);

    /// <summary>The <c>ce_type</c> and topic of a CLR type. Throws when it has no <see cref="EventTypeAttribute"/>.</summary>
    public static EventTypeAttribute Describe(Type eventType)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        return eventType.GetCustomAttribute<EventTypeAttribute>()
            ?? throw new InvalidOperationException($"{eventType.FullName} has no [EventType] attribute.");
    }
}

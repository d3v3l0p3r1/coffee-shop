using System.Reflection;
using System.Text.Json;
using CoffeeShop.Contracts;

namespace CoffeeShop.Messaging;

internal static class EventSerializer
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string TopicFor(Type eventType) =>
        eventType.GetCustomAttribute<TopicAttribute>()?.Name
        ?? throw new InvalidOperationException($"{eventType.Name} has no [Topic] attribute.");
}

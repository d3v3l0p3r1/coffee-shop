using System.Text.Json;
using System.Text.Json.Serialization;

namespace CoffeeShop.Messaging;

/// <summary>JSON settings of every event payload: camelCase, enums as strings, unknown fields ignored.</summary>
public static class EventSerialization
{
    /// <summary>Shared, read-only options.</summary>
    public static JsonSerializerOptions Options { get; } = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

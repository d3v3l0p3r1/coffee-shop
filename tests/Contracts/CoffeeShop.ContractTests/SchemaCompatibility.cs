using System.Text.Json.Nodes;

namespace CoffeeShop.ContractTests;

/// <summary>
/// Compares two JSON schemas of the same event. Breaking: a property removed or renamed, a property whose type
/// changed, or a property that became required. Adding optional properties is fine.
/// </summary>
internal static class SchemaCompatibility
{
    public static IReadOnlyList<string> BreakingChanges(JsonNode? old, JsonNode? current, string path = "$")
    {
        var problems = new List<string>();
        Compare(old, current, path, problems);
        return problems;
    }

    private static void Compare(JsonNode? old, JsonNode? current, string path, List<string> problems)
    {
        if (old is not JsonObject oldObject)
        {
            return;
        }

        if (current is not JsonObject currentObject)
        {
            problems.Add($"{path}: schema removed");
            return;
        }

        if (!JsonNode.DeepEquals(oldObject["type"], currentObject["type"]))
        {
            problems.Add($"{path}: type changed from {oldObject["type"]?.ToJsonString()} to {currentObject["type"]?.ToJsonString()}");
        }

        if (!JsonNode.DeepEquals(oldObject["enum"], currentObject["enum"]) && oldObject["enum"] is JsonArray oldEnum)
        {
            var currentValues = (currentObject["enum"] as JsonArray)?.Select(v => v?.ToJsonString()).ToHashSet() ?? [];
            foreach (var value in oldEnum.Where(v => !currentValues.Contains(v?.ToJsonString())))
            {
                problems.Add($"{path}: enum value {value?.ToJsonString()} removed");
            }
        }

        var oldRequired = Names(oldObject["required"]);
        foreach (var required in Names(currentObject["required"]).Where(r => !oldRequired.Contains(r)))
        {
            problems.Add($"{path}.{required}: became required");
        }

        if (oldObject["properties"] is JsonObject oldProperties)
        {
            var currentProperties = currentObject["properties"] as JsonObject;
            foreach (var (name, schema) in oldProperties)
            {
                if (currentProperties?[name] is not { } currentSchema)
                {
                    problems.Add($"{path}.{name}: removed or renamed");
                    continue;
                }

                Compare(schema, currentSchema, $"{path}.{name}", problems);
            }
        }

        Compare(oldObject["items"], currentObject["items"], $"{path}[]", problems);
    }

    private static HashSet<string> Names(JsonNode? node) =>
        node is JsonArray array ? [.. array.Select(n => n!.GetValue<string>())] : [];
}

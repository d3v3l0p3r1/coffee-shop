using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Schema;
using CoffeeShop.Messaging;

namespace CoffeeShop.ContractTests;

/// <summary>
/// The committed JSON schema of every event (<c>tests/Contracts/schemas/&lt;ce_type&gt;.json</c>) is the contract.
/// A change that breaks consumers fails here; a compatible change (new optional field) refreshes the file, which
/// must then be committed. A breaking change needs a new event type or a <c>.v2</c> topic.
/// </summary>
public sealed class SchemaTests
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    [Theory]
    [MemberData(nameof(Contracts.EventTypeNames), MemberType = typeof(Contracts))]
    public void Schema_is_compatible_with_the_committed_one(string ceType)
    {
        var current = SchemaOf(Contracts.ByName(ceType));
        var file = new FileInfo(Path.Combine(Contracts.RepoRoot().FullName, "tests", "Contracts", "schemas", $"{ceType}.json"));

        if (!file.Exists)
        {
            Write(file, current);
            Assert.Fail($"New event: wrote {file.Name}. Commit it.");
        }

        var committed = JsonNode.Parse(File.ReadAllText(file.FullName));
        var breaking = SchemaCompatibility.BreakingChanges(committed, current);
        Assert.True(breaking.Count == 0, $"{ceType} has breaking changes; add a new event type or a .v2 topic instead:\n{string.Join('\n', breaking)}");

        if (!JsonNode.DeepEquals(committed, current))
        {
            Write(file, current); // compatible change: refresh the snapshot, to be committed with the change
        }
    }

    [Theory]
    [MemberData(nameof(Contracts.EventTypeNames), MemberType = typeof(Contracts))]
    public void Event_survives_a_json_round_trip(string ceType)
    {
        var type = Contracts.ByName(ceType);
        var sample = SampleValues.Create(type);

        var json = JsonSerializer.Serialize(sample, type, EventSerialization.Options);
        var back = JsonSerializer.Deserialize(json, type, EventSerialization.Options);

        Assert.Equal(json, JsonSerializer.Serialize(back, type, EventSerialization.Options));
        Assert.Contains("\"storeId\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"StoreId\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Consumers_ignore_unknown_fields_and_read_enums_as_strings()
    {
        const string json = """{"ingredientId":"0193a1b2-0000-7000-8000-000000000001","delta":2.5,"quantityOnHand":10,"unit":"g","reason":"Waste","adjustedByStaffId":null,"storeId":"0193a1b2-0000-7000-8000-000000000002","occurredAt":"2026-12-07T15:00:00Z","addedLater":"x"}""";

        var stock = JsonSerializer.Deserialize<Inventory.Contracts.Events.StockAdjusted>(json, EventSerialization.Options)!;

        Assert.Equal(Inventory.Contracts.Events.StockAdjustmentReason.Waste, stock.Reason);
        Assert.Equal(2.5m, stock.Delta);
    }

    [Fact]
    public void Removing_a_property_is_breaking() =>
        Assert.Contains(Breaking("""{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"number"}}}""",
                                 """{"type":"object","properties":{"a":{"type":"string"}}}"""), p => p.Contains("$.b: removed", StringComparison.Ordinal));

    [Fact]
    public void Changing_a_type_is_breaking() =>
        Assert.Contains(Breaking("""{"type":"object","properties":{"a":{"type":"string"}}}""",
                                 """{"type":"object","properties":{"a":{"type":"number"}}}"""), p => p.Contains("$.a: type changed", StringComparison.Ordinal));

    [Fact]
    public void A_new_required_property_is_breaking() =>
        Assert.Contains(Breaking("""{"type":"object","properties":{"a":{"type":"string"}}}""",
                                 """{"type":"object","properties":{"a":{"type":"string"},"b":{"type":"string"}},"required":["b"]}"""), p => p.Contains("became required", StringComparison.Ordinal));

    [Fact]
    public void Removing_an_enum_value_is_breaking() =>
        Assert.Contains(Breaking("""{"type":"object","properties":{"r":{"enum":["Cash","Card"]}}}""",
                                 """{"type":"object","properties":{"r":{"enum":["Card"]}}}"""), p => p.Contains("\"Cash\" removed", StringComparison.Ordinal));

    [Fact]
    public void A_new_optional_property_is_fine() =>
        Assert.Empty(Breaking("""{"type":"object","properties":{"a":{"type":"string"}}}""",
                              """{"type":"object","properties":{"a":{"type":"string"},"b":{"type":["string","null"]}}}"""));

    private static IReadOnlyList<string> Breaking(string old, string current) =>
        SchemaCompatibility.BreakingChanges(JsonNode.Parse(old), JsonNode.Parse(current));

    private static JsonNode SchemaOf(Type type) =>
        EventSerialization.Options.GetJsonSchemaAsNode(type, new JsonSchemaExporterOptions { TreatNullObliviousAsNonNullable = true });

    private static void Write(FileInfo file, JsonNode schema)
    {
        file.Directory!.Create();
        File.WriteAllText(file.FullName, schema.ToJsonString(Indented) + "\n");
    }
}

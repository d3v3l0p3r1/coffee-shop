using System.Reflection;
using System.Xml.Linq;
using CoffeeShop.Messaging;

namespace CoffeeShop.ContractTests;

public sealed class ContractCatalogTests
{
    [Fact]
    public void Every_event_of_the_catalogue_exists()
    {
        string[] expected =
        [
            "coffeeshop.catalog.MenuItemChanged.v1", "coffeeshop.catalog.MenuItemAvailabilityChanged.v1",
            "coffeeshop.catalog.PriceChanged.v1", "coffeeshop.catalog.RecipeChanged.v1", "coffeeshop.catalog.StoreSettingsChanged.v1",
            "coffeeshop.ordering.OrderCreated.v1", "coffeeshop.ordering.OrderPlaced.v1",
            "coffeeshop.ordering.OrderCancelled.v1", "coffeeshop.ordering.OrderCompleted.v1",
            "coffeeshop.payments.PaymentSucceeded.v1", "coffeeshop.payments.PaymentFailed.v1",
            "coffeeshop.payments.RefundIssued.v1", "coffeeshop.payments.ReceiptIssued.v1",
            "coffeeshop.barista.OrderInProgress.v1", "coffeeshop.barista.OrderReady.v1",
            "coffeeshop.inventory.StockLevelLow.v1", "coffeeshop.inventory.StockDepleted.v1", "coffeeshop.inventory.StockAdjusted.v1",
            "coffeeshop.loyalty.PointsEarned.v1", "coffeeshop.loyalty.PointsReversed.v1", "coffeeshop.loyalty.RewardRedeemed.v1",
        ];

        Assert.Equal(expected.Order(StringComparer.Ordinal), Contracts.Registry.Types.Select(t => EventTypeRegistry.Describe(t).Type).Order(StringComparer.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Contracts.EventTypeNames), MemberType = typeof(Contracts))]
    public void Event_type_resolves_both_ways_and_lives_in_its_producers_contracts(string ceType)
    {
        var type = Contracts.ByName(ceType);
        var module = ceType.Split('.')[1];

        Assert.Equal(ceType, EventTypeRegistry.Describe(type).Type);
        Assert.Equal($"CoffeeShop.{char.ToUpperInvariant(module[0])}{module[1..]}.Contracts", type.Assembly.GetName().Name);
        Assert.StartsWith($"{module}.", EventTypeRegistry.Describe(type).Topic, StringComparison.Ordinal);
        Assert.EndsWith(".v1", ceType, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_topic_constant_is_in_the_topic_catalogue()
    {
        var constants = Contracts.Assemblies.SelectMany(a => a.GetTypes())
            .Where(t => t.IsAbstract && t.IsSealed && t.Name.EndsWith("Topics", StringComparison.Ordinal))
            .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static).Where(f => f.IsLiteral))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();

        Assert.Equal(7, constants.Count);
        Assert.All(constants, topic => Assert.Contains(TopicCatalog.All, t => t.Name == topic));
        Assert.Equal(9, TopicCatalog.All.Count); // 9 of the 10 event hubs of Event Hubs Standard
    }

    [Fact]
    public void Duplicate_event_types_fail()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new EventTypeRegistry([typeof(DuplicateA).Assembly]));
        Assert.Contains("coffeeshop.test.Duplicate.v1", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Contracts.EventTypeNames), MemberType = typeof(Contracts))]
    public void Every_event_has_xml_docs(string ceType)
    {
        var type = Contracts.ByName(ceType);
        var xml = XDocument.Load(Path.ChangeExtension(type.Assembly.Location, ".xml"));

        Assert.Contains(xml.Descendants("member"), m => (string?)m.Attribute("name") == $"T:{type.FullName}");
    }
}

[EventType("coffeeshop.test.Duplicate.v1", Topic = "test")]
internal sealed record DuplicateA : IntegrationEvent;

[EventType("coffeeshop.test.Duplicate.v1", Topic = "test")]
internal sealed record DuplicateB : IntegrationEvent;

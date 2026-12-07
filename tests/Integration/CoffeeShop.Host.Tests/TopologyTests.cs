using System.Text.Json;
using CoffeeShop.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Host.Tests;

/// <summary>infra/topics.json (the event hubs Bicep creates) must match the code: TopicCatalog and the modules' consumers.</summary>
public sealed class TopologyTests
{
    private sealed record TopicFile(int RetentionDays, List<TopicEntry> Topics);

    private sealed record TopicEntry(string Name, int Partitions, bool Compacted, List<string> ConsumerGroups);

    [Fact]
    public void Infra_topics_match_the_topic_catalog()
    {
        var infra = Load().Topics.Select(t => (t.Name, t.Partitions, t.Compacted)).Order();
        var code = TopicCatalog.All.Select(t => (t.Name, t.Partitions, t.Compacted)).Order();
        Assert.Equal(code, infra);
        Assert.True(TopicCatalog.All.Count <= 10, "Event Hubs Standard allows 10 event hubs per namespace.");
    }

    [Fact]
    public void Every_module_consumer_has_a_consumer_group_on_each_topic_it_reads()
    {
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Modules:Loyalty:Enabled", "true");
            web.UseSetting("Modules:Notifications:Enabled", "true");
        });
        var groups = host.Services.GetRequiredService<ConsumerTopology>().Groups;
        var registry = new EventTypeRegistry(AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.EndsWith(".Contracts", StringComparison.Ordinal) == true));
        var infra = Load().Topics.ToDictionary(t => t.Name, t => t.ConsumerGroups);

        var missing = new List<string>();
        foreach (var (group, types) in groups)
        {
            var topics = types
                .Select(type => EventTypeRegistry.Describe(registry.Resolve(type) ?? throw new InvalidOperationException($"Unknown event type {type}")).Topic)
                .Append(RetryHeaders.RetryTopic)
                .Distinct();
            missing.AddRange(topics.Where(topic => !infra.TryGetValue(topic, out var consumers) || !consumers.Contains(group)).Select(topic => $"{topic}: {group}"));
        }

        Assert.True(missing.Count == 0, $"Add these consumer groups to infra/topics.json: {string.Join(", ", missing)}");
        Assert.All(infra.Values, consumers => Assert.True(consumers.Count <= 20, "Event Hubs Standard allows 20 consumer groups per event hub."));
    }

    private static TopicFile Load()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CoffeeShop.slnx")))
        {
            dir = dir.Parent;
        }

        var path = Path.Combine(dir?.FullName ?? throw new InvalidOperationException("Repository root not found."), "infra", "topics.json");
        return JsonSerializer.Deserialize<TopicFile>(File.ReadAllText(path), JsonSerializerOptions.Web)!;
    }
}

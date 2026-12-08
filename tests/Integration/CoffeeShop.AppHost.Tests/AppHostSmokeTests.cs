using System.Net;
using Aspire.Hosting.Testing;
using CoffeeShop.Messaging;
using Confluent.Kafka;

namespace CoffeeShop.AppHost.Tests;

[Trait("Category", "Integration")]
public sealed class AppHostSmokeTests(AspireFixture aspire)
{
    [Fact]
    public async Task Host_becomes_healthy_after_migrations()
    {
        var ct = TestContext.Current.CancellationToken;
        using var client = aspire.App.CreateHttpClient("host");
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        // The host created every catalogue topic with its partition count.
        var bootstrap = await aspire.App.GetConnectionStringAsync("kafka", ct);
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
        var topics = admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.ToDictionary(t => t.Topic, t => t.Partitions.Count);
        foreach (var topic in TopicCatalog.All)
        {
            Assert.Equal(topic.Partitions, topics.GetValueOrDefault(topic.Name));
        }
    }
}

using System.Net;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using CoffeeShop.Messaging;
using Confluent.Kafka;

namespace CoffeeShop.AppHost.Tests;

/// <summary>Starts the whole local system (Kafka, Postgres, migrate, host) like <c>aspire run</c>. Needs Docker.</summary>
[Trait("Category", "Integration")]
public sealed class AppHostSmokeTests
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(4);

    [Fact]
    public async Task Host_becomes_healthy_after_migrations()
    {
        var ct = TestContext.Current.CancellationToken;
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.CoffeeShop_AppHost>(ct);
        await using var app = await builder.BuildAsync(ct);
        await app.StartAsync(ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(StartupTimeout);
        await app.ResourceNotifications.WaitForResourceAsync("migrate", KnownResourceStates.Finished, timeout.Token);
        await app.ResourceNotifications.WaitForResourceHealthyAsync("host", timeout.Token);

        using var client = app.CreateHttpClient("host");
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        // The host created every catalogue topic with its partition count.
        var bootstrap = await app.GetConnectionStringAsync("kafka", ct);
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
        var topics = admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.ToDictionary(t => t.Topic, t => t.Partitions.Count);
        foreach (var topic in TopicCatalog.All)
        {
            Assert.Equal(topic.Partitions, topics.GetValueOrDefault(topic.Name));
        }
    }
}

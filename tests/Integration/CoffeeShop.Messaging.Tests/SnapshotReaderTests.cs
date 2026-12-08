using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Messaging.Tests;

/// <summary><see cref="ISnapshotReader"/> against a real broker: how a module builds its local copy (T18).</summary>
[Trait("Category", "Integration")]
public sealed class SnapshotReaderTests(KafkaFixture kafka)
{
    private const string Topic = "catalog.menu-snapshot.v1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_the_topic_from_the_beginning_to_its_end_with_tombstones_and_headers()
    {
        var run = $"snap-{Guid.NewGuid():N}";
        var store = Guid.CreateVersion7();
        using var host = kafka.BuildHost(_ => { });
        var producer = host.Services.GetRequiredService<IKafkaProducer>();
        await producer.ProduceAsync(KafkaProducer.Build($"{run}:1", new Ping(run, 1) { StoreId = store }, cause: null, topic: Topic), Ct);
        await producer.ProduceAsync(KafkaProducer.Build($"{run}:2", new Ping(run, 2) { StoreId = store }, cause: null, topic: Topic), Ct);
        await producer.ProduceAsync(KafkaProducer.BuildTombstone<Ping>(Topic, $"{run}:2", store, DateTimeOffset.UtcNow, cause: null), Ct);

        var read = new List<SnapshotMessage>();
        var total = await host.Services.GetRequiredService<ISnapshotReader>().ReadAsync(Topic, (message, _) =>
        {
            read.Add(message);
            return Task.CompletedTask;
        }, Ct);

        var mine = read.Where(m => m.Key.StartsWith(run, StringComparison.Ordinal)).ToList();
        Assert.True(total >= 3);
        Assert.All(mine, m => Assert.Equal(("coffeeshop.barista.TestPing.v1", store), (m.Type, m.StoreId)));
        Assert.Equal(1, JsonSerializer.Deserialize<Ping>(mine.Single(m => m.Key == $"{run}:1").Payload!, EventSerialization.Options)!.Number);
        Assert.Equal([false, true], mine.Where(m => m.Key == $"{run}:2").Select(m => m.Payload is null));
    }

    [Fact]
    public async Task An_empty_or_fully_read_topic_returns_at_once()
    {
        using var host = kafka.BuildHost(_ => { });
        var reader = host.Services.GetRequiredService<ISnapshotReader>();

        var started = DateTime.UtcNow;
        var count = await reader.ReadAsync("platform.dlq.v1", (_, _) => Task.CompletedTask, Ct);

        Assert.True(count >= 0);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(30));
    }
}

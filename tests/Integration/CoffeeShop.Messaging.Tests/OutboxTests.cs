using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Persistence;
using Confluent.Kafka;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Messaging.Tests;

[Trait("Category", "Integration")]
public sealed class OutboxTests(KafkaFixture kafka, PostgresFixture postgres)
{
    private const string Topic = "barista.ticket-events.v1";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_rolled_back_change_sends_nothing_and_a_committed_one_is_sent_with_its_trace()
    {
        var run = NewRun();
        using var host = Host();
        await host.StartAsync(Ct);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            Write(scope, run, 1);
            await db.SaveChangesAsync(Ct);
            await transaction.RollbackAsync(Ct);
        }

        using var source = new ActivitySource("CoffeeShop.Tests.Outbox");
        using var listener = ListenAll();
        string traceId;
        using (var activity = source.StartActivity("place order"))
        {
            traceId = activity!.TraceId.ToString();
            await using var scope = host.Services.CreateAsyncScope();
            Write(scope, run, 2);
            await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
        }

        await Until(() => Read(run).Count == 1);
        await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
        var message = Assert.Single(Read(run));
        Assert.Equal(2, message.Number);
        Assert.Contains(traceId, message.Headers[EventHeaders.TraceParent], StringComparison.Ordinal);
        await using (var scope = host.Services.CreateAsyncScope())
        {
            Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().Notes.CountAsync(n => n.Run == run, Ct));
        }

        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Rows_committed_while_no_relay_runs_are_sent_once_a_relay_starts()
    {
        var run = NewRun();
        using (var crashed = Host(relay: false))
        {
            await using var scope = crashed.Services.CreateAsyncScope();
            for (var i = 1; i <= 5; i++)
            {
                Write(scope, run, i);
            }

            await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
            await Assert.ThrowsAsync<MessagingAssertionException>(() =>
                scope.ServiceProvider.GetRequiredService<ProbeDbContext>().ShouldHavePublishedAsync<NoteAdded>(run, Ct)); // five, not one
            Assert.Equal(5, (await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().OutboxEventsAsync<NoteAdded>(run, Ct)).Count);
        }

        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.Empty(Read(run));

        using var restarted = Host();
        await restarted.StartAsync(Ct);
        await Until(() => Read(run).Count == 5);
        Assert.Equal([1, 2, 3, 4, 5], Read(run).Select(m => m.Number));
        await restarted.StopAsync(Ct);
    }

    [Fact]
    public async Task Two_relays_send_each_of_1000_rows_once_and_keep_per_key_order()
    {
        var run = NewRun();
        using (var writer = Host(relay: false))
        {
            for (var batch = 0; batch < 10; batch++)
            {
                await using var scope = writer.Services.CreateAsyncScope();
                for (var i = 0; i < 100; i++)
                {
                    var number = batch * 100 + i;
                    Publish(scope, $"{run}-{number % 10}", run, number);
                }

                await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
            }
        }

        using var first = Host();
        using var second = Host();
        await Task.WhenAll(first.StartAsync(Ct), second.StartAsync(Ct));
        await Until(() => Read(run, prefix: true).Count >= 1000);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);

        var messages = Read(run, prefix: true);
        Assert.Equal(1000, messages.Count);
        Assert.Equal(1000, messages.Select(m => m.Headers[EventHeaders.Id]).Distinct().Count());
        foreach (var key in messages.GroupBy(m => m.Key))
        {
            var numbers = key.Select(m => m.Number).ToList();
            Assert.Equal(numbers.Order(), numbers);
        }

        await Task.WhenAll(first.StopAsync(Ct), second.StopAsync(Ct));
    }

    [Fact]
    public async Task Median_outbox_to_kafka_latency_is_under_200_ms()
    {
        var run = NewRun();
        using var host = Host();
        await host.StartAsync(Ct);
        await Task.Delay(TimeSpan.FromSeconds(1), Ct); // relay started and idle

        var written = new Dictionary<int, DateTimeOffset>();
        for (var i = 1; i <= 20; i++)
        {
            await using var scope = host.Services.CreateAsyncScope();
            Write(scope, run, i);
            await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
            written[i] = DateTimeOffset.UtcNow;
            await Task.Delay(50, Ct);
        }

        await Until(() => Read(run).Count == 20);
        var latencies = Read(run).Select(m => (m.Timestamp - written[m.Number]).TotalMilliseconds).Order().ToList();
        var median = latencies[latencies.Count / 2];
        Assert.True(median < 200, $"median {median:F0} ms; all: {string.Join(", ", latencies.Select(l => l.ToString("F0", System.Globalization.CultureInfo.InvariantCulture)))}");
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task A_message_delivered_twice_has_one_effect()
    {
        var run = NewRun();
        using var host = Host(consume: true);
        await host.StartAsync(Ct);
        var producer = host.Services.GetRequiredService<IKafkaProducer>();
        var duplicate = KafkaProducer.Build(run, new NoteAdded(run, 1) { StoreId = Guid.CreateVersion7() }, cause: null);

        await producer.ProduceAsync(duplicate, Ct);
        await producer.ProduceAsync(duplicate, Ct);
        await producer.ProduceAsync(KafkaProducer.Build(run, new NoteAdded(run, 2) { StoreId = Guid.CreateVersion7() }, cause: null), Ct);

        await Until(() => Notes(host, run).Contains(2));
        Assert.Equal([1, 2], Notes(host, run).Order());
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task The_harness_passes_a_handler_behind_the_inbox()
    {
        var run = NewRun();
        using var host = Host();
        var state = await HandlerHarness.DeliverTwiceAsync<NoteAdded, NoteAddedHandler>(
            host.Services, ProbeDbContext.Name, new NoteAdded(run, 7) { StoreId = Guid.CreateVersion7() },
            async services => await services.GetRequiredService<ProbeDbContext>().Notes.CountAsync(n => n.Run == run, Ct),
            ct: Ct);
        Assert.Equal(1, state);

        await Assert.ThrowsAsync<MessagingAssertionException>(() => HandlerHarness.DeliverTwiceAsync<NoteAdded, NoteAddedHandler>(
            host.Services, "no-such-module", new NoteAdded(run, 8) { StoreId = Guid.CreateVersion7() },
            async services => await services.GetRequiredService<ProbeDbContext>().Notes.CountAsync(n => n.Run == run, Ct),
            ct: Ct));
    }

    [Fact]
    public async Task Outbox_backlog_metrics_are_exported()
    {
        using (var writer = Host(relay: false))
        {
            await using var scope = writer.Services.CreateAsyncScope();
            Write(scope, NewRun(), 1);
            await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
        }

        var seen = new Dictionary<string, double>();
        using var meters = new MeterListener();
        meters.InstrumentPublished = (instrument, l) =>
        {
            if (instrument.Meter.Name == "CoffeeShop.Messaging" && instrument.Name.StartsWith("outbox.", StringComparison.Ordinal))
            {
                l.EnableMeasurementEvents(instrument);
            }
        };
        meters.SetMeasurementEventCallback<long>((i, value, tags, _) => Record(i, value, tags));
        meters.SetMeasurementEventCallback<double>((i, value, tags, _) => Record(i, value, tags));
        meters.Start();

        using var host = Host();
        await host.StartAsync(Ct);
        await Until(() =>
        {
            meters.RecordObservableInstruments();
            return seen.ContainsKey("outbox.pending") && seen.ContainsKey("outbox.oldest_age_seconds");
        });
        await host.StopAsync(Ct);

        void Record(Instrument instrument, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
        {
            foreach (var tag in tags)
            {
                if (tag is { Key: "module", Value: ProbeDbContext.Name })
                {
                    lock (seen)
                    {
                        seen[instrument.Name] = value;
                    }
                }
            }
        }
    }

    [Fact]
    public async Task A_snapshot_and_a_tombstone_reach_the_compacted_topic_with_the_tombstone_as_a_null_value()
    {
        const string snapshotTopic = "catalog.menu-snapshot.v1";
        var run = NewRun();
        using var host = Host();
        await host.StartAsync(Ct);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var events = scope.ServiceProvider.GetRequiredService<IEventPublisher>();
            var store = Guid.CreateVersion7();
            events.PublishSnapshot(snapshotTopic, $"note:{run}", new NoteAdded(run, 1) { StoreId = store });
            events.PublishTombstone<NoteAdded>(snapshotTopic, $"note:{run}", store);
            Assert.Throws<ArgumentException>(() => events.PublishSnapshot(Topic, $"note:{run}", new NoteAdded(run, 2) { StoreId = store }));
            await scope.ServiceProvider.GetRequiredService<ProbeDbContext>().SaveChangesAsync(Ct);
        }

        List<(string? Value, string Type)> messages = [];
        await Until(() => (messages = ReadRaw(snapshotTopic, $"note:{run}")).Count == 2);
        Assert.Equal(1, System.Text.Json.JsonSerializer.Deserialize<NoteAdded>(messages[0].Value!, EventSerialization.Options)!.Number);
        Assert.Null(messages[1].Value);
        Assert.All(messages, m => Assert.Equal("coffeeshop.probe.NoteAdded.v1", m.Type));
        await host.StopAsync(Ct);
    }

    private static string NewRun() => Guid.CreateVersion7().ToString("N");

    private IHost Host(bool relay = true, bool consume = false) => kafka.BuildHost(
        builder =>
        {
            builder.AddModuleDbContext<ProbeDbContext>(ProbeDbContext.Name);
            if (consume)
            {
                builder.AddModuleConsumer(ProbeDbContext.Name, c => c.AddEventHandler<NoteAdded, NoteAddedHandler>());
            }
        },
        ("ConnectionStrings:coffeeshop", postgres.ConnectionString),
        ("Kafka:OutboxRelay", relay ? "true" : "false"));

    /// <summary>A business change plus its event, as module code does it.</summary>
    private static void Write(AsyncServiceScope scope, string run, int number)
    {
        scope.ServiceProvider.GetRequiredService<ProbeDbContext>().Notes.Add(new Note { Run = run, Number = number });
        Publish(scope, run, run, number);
    }

    private static void Publish(AsyncServiceScope scope, string key, string run, int number) =>
        scope.ServiceProvider.GetRequiredService<IEventPublisher>().Publish(key, new NoteAdded(run, number) { StoreId = Guid.CreateVersion7() });

    private static List<int> Notes(IHost host, string run)
    {
        using var scope = host.Services.CreateScope();
        return [.. scope.ServiceProvider.GetRequiredService<ProbeDbContext>().Notes.Where(n => n.Run == run).Select(n => n.Number)];
    }

    private static ActivityListener ListenAll()
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = _ => true,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private sealed record Received(string Key, int Number, DateTimeOffset Timestamp, Dictionary<string, string> Headers);

    /// <summary>NoteAdded messages of this run on the topic, in partition order.</summary>
    private List<Received> Read(string run, bool prefix = false)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = $"reader-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        var partitions = admin.GetMetadata(Topic, TimeSpan.FromSeconds(5)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(Topic, p.PartitionId, Offset.Beginning)).ToList();
        consumer.Assign(partitions);
        var result = new List<Received>();
        var eof = new HashSet<int>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (eof.Count < partitions.Count && DateTime.UtcNow < deadline)
        {
            var message = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (message is null)
            {
                continue;
            }

            if (message.IsPartitionEOF)
            {
                eof.Add(message.Partition.Value);
                continue;
            }

            var key = message.Message.Key;
            if (prefix ? !key.StartsWith(run, StringComparison.Ordinal) : key != run)
            {
                continue;
            }

            var headers = message.Message.Headers.ToDictionary(h => h.Key, h => Encoding.UTF8.GetString(h.GetValueBytes()));
            if (headers.GetValueOrDefault(EventHeaders.Type) != "coffeeshop.probe.NoteAdded.v1")
            {
                continue;
            }

            var note = System.Text.Json.JsonSerializer.Deserialize<NoteAdded>(message.Message.Value, EventSerialization.Options)!;
            result.Add(new Received(key, note.Number, message.Message.Timestamp.UtcDateTime, headers));
        }

        return result;
    }

    private List<(string? Value, string Type)> ReadRaw(string topic, string key)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = $"reader-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(5)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(topic, p.PartitionId, Offset.Beginning)).ToList();
        consumer.Assign(partitions);
        var result = new List<(string? Value, string Type)>();
        var eof = new HashSet<int>();
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (eof.Count < partitions.Count && DateTime.UtcNow < deadline)
        {
            var message = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (message is null)
            {
                continue;
            }

            if (message.IsPartitionEOF)
            {
                eof.Add(message.Partition.Value);
                continue;
            }

            if (message.Message.Key == key)
            {
                result.Add((message.Message.Value, Encoding.UTF8.GetString(message.Message.Headers.GetLastBytes(EventHeaders.Type))));
            }
        }

        return result;
    }

    private static async Task Until(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + Wait;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition not met in time.");
            }

            await Task.Delay(200, Ct);
        }
    }
}

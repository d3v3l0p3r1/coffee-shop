using System.Diagnostics;
using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Messaging.Tests;

[Trait("Category", "Integration")]
public sealed class ConsumerTests(KafkaFixture kafka)
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(60);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Transient_failures_are_retried_in_process_without_the_retry_topic()
    {
        var run = NewRun();
        var failures = 0;
        using var host = Host(run, groups: ["a"]);
        Probe(host).Behaviour = (ping, _) =>
            ping.Run == run && Interlocked.Increment(ref failures) <= 2 ? throw new TimeoutException("db timeout") : Task.CompletedTask;
        await host.StartAsync(Ct);

        await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });

        await Until(() => Handled(host, run).Count == 1);
        Assert.Equal(3, failures);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Single(Handled(host, run));
        Assert.Empty(ReadAll(RetryHeaders.RetryTopic, run));
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task A_handler_that_always_fails_goes_through_the_retry_topic_to_the_dlq_without_blocking_others()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a"]);
        Probe(host).Behaviour = (ping, _) =>
            ping.Run == run && ping.Number == 1 ? throw new InvalidOperationException("always broken") : Task.CompletedTask;
        await host.StartAsync(Ct);

        await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
        await PublishAsync(host, new Ping(run, 2) { StoreId = Guid.CreateVersion7() });

        await Until(() => Handled(host, run).Any(h => h.Event.Number == 2));
        await Until(() => ReadAll(RetryHeaders.DeadLetterTopic, run).Count == 1);

        var retries = ReadAll(RetryHeaders.RetryTopic, run);
        Assert.Equal(["2", "3", "4"], retries.Select(r => r[RetryHeaders.Attempt]));
        var due = retries.Select(r => DateTimeOffset.Parse(r[RetryHeaders.NotBefore], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.True(due[1] - due[0] >= TimeSpan.FromSeconds(1.5) && due[2] - due[1] >= TimeSpan.FromSeconds(2.5), "delays grow");

        var dead = ReadAll(RetryHeaders.DeadLetterTopic, run).Single();
        Assert.Equal("System.InvalidOperationException", dead[RetryHeaders.ErrorType]);
        Assert.Equal("always broken", dead[RetryHeaders.ErrorMessage]);
        Assert.Equal("barista.ticket-events.v1", dead[RetryHeaders.OriginTopic]);
        Assert.Equal($"a-{run}", dead[RetryHeaders.TargetGroup]);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task A_running_group_reports_its_lag_and_a_stopped_one_does_not()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a"]);
        await host.StartAsync(Ct);

        await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
        await Until(() => Handled(host, run).Count == 1);

        await Until(() => MessagingTelemetry.Consumers.TryGetValue($"a-{run}", out var lag) && lag.Messages == 0 && lag.Seconds < 5);
        await host.StopAsync(Ct);
        Assert.False(MessagingTelemetry.Consumers.ContainsKey($"a-{run}"));
    }

    [Fact]
    public async Task Invalid_json_goes_straight_to_the_dlq()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a"]);
        await host.StartAsync(Ct);

        await ProduceRawAsync("coffeeshop.barista.TestPing.v1", run, "{ not json");

        await Until(() => ReadAll(RetryHeaders.DeadLetterTopic, run).Count == 1);
        Assert.Empty(ReadAll(RetryHeaders.RetryTopic, run));
        Assert.Equal(typeof(NonRetryableException).FullName, ReadAll(RetryHeaders.DeadLetterTopic, run)[0][RetryHeaders.ErrorType]);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Unregistered_event_types_are_skipped_and_committed()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a"]);
        await host.StartAsync(Ct);

        await ProduceRawAsync("coffeeshop.barista.SomethingElse.v1", run, "{}");
        await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });

        await Until(() => Handled(host, run).Count == 1);
        await host.StopAsync(Ct);
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        var offsets = await admin.ListConsumerGroupOffsetsAsync([new ConsumerGroupTopicPartitions($"a-{run}", null)]);
        Assert.Empty(ReadAll(RetryHeaders.DeadLetterTopic, run));
        Assert.Contains(offsets.Single().Partitions, p => p.Topic == "barista.ticket-events.v1" && p.Offset.Value > 0);
    }

    [Fact]
    public async Task A_rewound_group_handles_again_only_what_came_after_the_time()
    {
        var run = NewRun();
        DateTimeOffset restoreTime;
        using (var first = Host(run, groups: ["a"]))
        {
            await first.StartAsync(Ct);
            await PublishAsync(first, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
            await PublishAsync(first, new Ping(run, 2) { StoreId = Guid.CreateVersion7() });
            await Until(() => Handled(first, run).Count == 2);
            await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
            restoreTime = DateTimeOffset.UtcNow;
            await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
            await PublishAsync(first, new Ping(run, 3) { StoreId = Guid.CreateVersion7() });
            await Until(() => Handled(first, run).Count == 3);
            await first.StopAsync(Ct);

            var moved = await first.Services.GetRequiredService<ConsumerGroupRewinder>().RewindAsync($"a-{run}", restoreTime, Ct);
            // Back by ping 3 at least; other tests publish to the same topic in parallel, so maybe by more.
            Assert.Contains(moved, m => m.Topic == "barista.ticket-events.v1" && m.From > m.To);
            Assert.DoesNotContain(moved, m => m.From <= m.To); // only back, never forward
            await Assert.ThrowsAsync<InvalidOperationException>(() => first.Services.GetRequiredService<ConsumerGroupRewinder>().RewindAsync("nobody", restoreTime, Ct));
        }

        using var second = Host(run, groups: ["a"]);
        await second.StartAsync(Ct);
        await Until(() => Handled(second, run).Count == 1);
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Equal([3], Handled(second, run).Select(h => h.Event.Number));
        await second.StopAsync(Ct);
    }

    [Fact]
    public async Task A_message_whose_handler_was_interrupted_is_delivered_again()
    {
        var run = NewRun();
        var started = new TaskCompletionSource();
        using (var first = Host(run, groups: ["a"]))
        {
            Probe(first).Behaviour = async (ping, _) =>
            {
                if (ping.Run == run)
                {
                    started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(30));
                }
            };
            await first.StartAsync(Ct);
            await PublishAsync(first, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
            await started.Task.WaitAsync(Wait, Ct);
            await first.StopAsync(new CancellationTokenSource(TimeSpan.FromSeconds(2)).Token); // "kill" mid-handler
        }

        using var second = Host(run, groups: ["a"]);
        await second.StartAsync(Ct);
        await Until(() => Handled(second, run).Count == 1);
        await second.StopAsync(Ct);
    }

    [Fact]
    public async Task Two_modules_each_receive_every_message_with_their_own_offsets()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a", "b"]);
        await host.StartAsync(Ct);

        for (var i = 1; i <= 5; i++)
        {
            await PublishAsync(host, new Ping(run, i) { StoreId = Guid.CreateVersion7() });
        }

        await Until(() => Handled(host, run).Count == 10);
        Assert.Equal(5, Handled(host, run).Count(h => h.Group == "a"));
        Assert.Equal(5, Handled(host, run).Count(h => h.Group == "b"));
        Assert.Equal(host.Services.GetRequiredService<ConsumerTopology>().Groups.Keys.Order(), [$"a-{run}", $"b-{run}"]);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Producer_and_consumer_spans_are_one_trace_with_the_envelope_in_the_context()
    {
        var run = NewRun();
        var activities = new System.Collections.Concurrent.ConcurrentBag<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name is "CoffeeShop.Messaging" or "test",
            Sample = (ref _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activities.Add,
        };
        ActivitySource.AddActivityListener(listener);
        using var source = new ActivitySource("test");
        using var host = Host(run, groups: ["a"]);
        await host.StartAsync(Ct);

        string traceId;
        using (var request = source.StartActivity("http request"))
        {
            traceId = request!.TraceId.ToString();
            await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
        }

        await Until(() => Handled(host, run).Count == 1);
        await Until(() => activities.Any(a => a.Kind == ActivityKind.Consumer && a.TraceId.ToString() == traceId));
        Assert.Contains(activities, a => a.Kind == ActivityKind.Producer && a.TraceId.ToString() == traceId);
        var consumer = activities.First(a => a.Kind == ActivityKind.Consumer && a.TraceId.ToString() == traceId);
        Assert.Equal($"a-{run}", consumer.GetTagItem("messaging.consumer.group.name"));

        var context = Handled(host, run).Single().Context;
        Assert.Equal(7, context.MessageId.Version);
        Assert.Equal("coffeeshop.barista.TestPing.v1", context.Type);
        Assert.Equal(run, context.Key);
        Assert.Equal(1, context.Attempt);
        await host.StopAsync(Ct);
    }

    [Fact]
    public async Task Dlq_replay_redelivers_to_the_failed_group_only_or_to_every_group_from_the_origin_topic()
    {
        var run = NewRun();
        using var host = Host(run, groups: ["a", "b"]);
        var broken = true;
        Probe(host).Behaviour = (ping, _) => ping.Run == run && broken ? throw new NonRetryableException("bad data") : Task.CompletedTask;
        await host.StartAsync(Ct);

        await PublishAsync(host, new Ping(run, 1) { StoreId = Guid.CreateVersion7() });
        await Until(() => ReadAll(RetryHeaders.DeadLetterTopic, run).Count == 1 && Handled(host, run).Count == 1);
        broken = false;

        var replayer = host.Services.GetRequiredService<DeadLetterReplayer>();
        // Other tests' poison messages are dead-lettered by every new group too, so select by id as an operator would.
        var id = Guid.Parse(ReadAll(RetryHeaders.DeadLetterTopic, run).Single()[EventHeaders.Id]);
        var filter = new DeadLetterFilter { Group = $"a-{run}", MessageIds = new HashSet<Guid> { id } };
        var listed = await replayer.ReplayAsync(filter, ReplayTarget.FailedGroup, dryRun: true, Ct);
        Assert.Equal("coffeeshop.barista.TestPing.v1", Assert.Single(listed).Type);
        Assert.Empty(ReadAll(RetryHeaders.RetryTopic, run));

        await replayer.ReplayAsync(filter, ReplayTarget.FailedGroup, dryRun: false, Ct);
        await Until(() => Handled(host, run).Any(h => h.Group == "a"));
        await Task.Delay(TimeSpan.FromSeconds(2), Ct);
        Assert.Single(Handled(host, run), h => h.Group == "b");

        await replayer.ReplayAsync(filter, ReplayTarget.OriginTopic, dryRun: false, Ct);
        await Until(() => Handled(host, run).Count(h => h.Group == "a") == 2 && Handled(host, run).Count(h => h.Group == "b") == 2);
        await host.StopAsync(Ct);
    }

    private static string NewRun() => Guid.CreateVersion7().ToString("N");

    private IHost Host(string run, string[] groups) => kafka.BuildHost(builder =>
    {
        foreach (var group in groups)
        {
            builder.AddModuleConsumer($"{group}-{run}", c =>
            {
                if (group == "a")
                {
                    c.AddEventHandler<Ping, PingHandlerA>();
                }
                else
                {
                    c.AddEventHandler<Ping, PingHandlerB>();
                }
            });
        }
    });

    private static Probe Probe(IHost host) => host.Services.GetRequiredService<Probe>();

    private static List<(string Group, Ping Event, MessageContext Context)> Handled(IHost host, string run) =>
        [.. Probe(host).Handled.Where(h => h.Event.Run == run)];

    // These tests are about the consumer: produce directly, without the outbox.
    private static Task PublishAsync(IHost host, Ping ping) =>
        host.Services.GetRequiredService<IKafkaProducer>().ProduceAsync(KafkaProducer.Build(ping.Run, ping, cause: null), Ct);

    private async Task ProduceRawAsync(string type, string key, string payload)
    {
        using var producer = new ProducerBuilder<string, string>(new ProducerConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        await producer.ProduceAsync("barista.ticket-events.v1", new Message<string, string>
        {
            Key = key,
            Value = payload,
            Headers = new Headers { { EventHeaders.Type, Encoding.UTF8.GetBytes(type) }, { EventHeaders.Id, Encoding.UTF8.GetBytes(Guid.CreateVersion7().ToString()) } },
        }, Ct);
    }

    /// <summary>All messages with key <paramref name="run"/> on a topic, as header dictionaries.</summary>
    private List<Dictionary<string, string>> ReadAll(string topic, string run)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = kafka.BootstrapServers,
            GroupId = $"reader-{Guid.NewGuid():N}",
            AutoOffsetReset = AutoOffsetReset.Earliest,
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = kafka.BootstrapServers }).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(5)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(topic, p.PartitionId, Offset.Beginning)).ToList();
        consumer.Assign(partitions);
        var result = new List<Dictionary<string, string>>();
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

            if (message.Message.Key == run)
            {
                result.Add(message.Message.Headers.ToDictionary(h => h.Key, h => Encoding.UTF8.GetString(h.GetValueBytes())));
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

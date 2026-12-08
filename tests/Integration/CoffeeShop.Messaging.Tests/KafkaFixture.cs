using System.Collections.Concurrent;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.Kafka;

[assembly: AssemblyFixture(typeof(CoffeeShop.Messaging.Tests.KafkaFixture))]

namespace CoffeeShop.Messaging.Tests;

/// <summary>One Kafka broker for the run, with every catalogue topic created (auto-create off, like Event Hubs).</summary>
public sealed class KafkaFixture : IAsyncLifetime
{
    private readonly KafkaContainer _kafka = new KafkaBuilder("confluentinc/cp-kafka:7.9.0")
        .WithEnvironment("KAFKA_AUTO_CREATE_TOPICS_ENABLE", "false")
        .Build();

    public string BootstrapServers => _kafka.GetBootstrapAddress();

    public async ValueTask InitializeAsync()
    {
        await _kafka.StartAsync();
        using var host = BuildHost(_ => { }, ("Kafka:CreateTopics", "true"));
        await host.StartAsync();
        await host.StopAsync();
    }

    public ValueTask DisposeAsync() => _kafka.DisposeAsync();

    /// <summary>A host with messaging, fast retry delays and the given modules' consumers.</summary>
    internal IHost BuildHost(Action<IHostApplicationBuilder> configure, params (string Key, string Value)[] settings)
    {
        var builder = Host.CreateApplicationBuilder();
        var config = new Dictionary<string, string?>
        {
            ["Kafka:BootstrapServers"] = BootstrapServers,
            ["Kafka:HandlerRetryDelays:0"] = "00:00:00.020",
            ["Kafka:HandlerRetryDelays:1"] = "00:00:00.020",
            ["Kafka:RetryTopicDelays:0"] = "00:00:01",
            ["Kafka:RetryTopicDelays:1"] = "00:00:02",
            ["Kafka:RetryTopicDelays:2"] = "00:00:03",
        };
        foreach (var (key, value) in settings)
        {
            config[key] = value;
        }

        builder.Configuration.AddInMemoryCollection(config);
        builder.AddKafkaMessaging();
        builder.Services.AddSingleton<Probe>();
        configure(builder);
        return builder.Build();
    }
}

/// <summary>Records what handlers saw and decides how they behave.</summary>
internal sealed class Probe
{
    public ConcurrentQueue<(string Group, Ping Event, MessageContext Context)> Handled { get; } = new();

    public Func<Ping, MessageContext, Task> Behaviour { get; set; } = (_, _) => Task.CompletedTask;
}

/// <summary>Test event on a catalogue topic. <c>Run</c> isolates tests that share the broker.</summary>
[EventType("coffeeshop.barista.TestPing.v1", Topic = "barista.ticket-events.v1")]
internal sealed record Ping(string Run, int Number) : IntegrationEvent;

internal sealed class PingHandlerA(Probe probe) : IEventHandler<Ping>
{
    public async Task HandleAsync(Ping @event, MessageContext context, CancellationToken cancellationToken)
    {
        await probe.Behaviour(@event, context);
        probe.Handled.Enqueue(("a", @event, context));
    }
}

internal sealed class PingHandlerB(Probe probe) : IEventHandler<Ping>
{
    public Task HandleAsync(Ping @event, MessageContext context, CancellationToken cancellationToken)
    {
        probe.Handled.Enqueue(("b", @event, context));
        return Task.CompletedTask;
    }
}

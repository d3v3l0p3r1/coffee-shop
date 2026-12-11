using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace CoffeeShop.Messaging;

/// <summary>Traces and metrics of the messaging building block (OpenTelemetry messaging conventions).</summary>
internal static class MessagingTelemetry
{
    public const string Name = "CoffeeShop.Messaging";

    public static readonly ActivitySource Source = new(Name);

    private static readonly Meter Meter = new(Name);

    public static readonly Counter<long> Produced = Meter.CreateCounter<long>("messaging.produced", description: "Messages produced");

    public static readonly Counter<long> Consumed = Meter.CreateCounter<long>("messaging.consumed", description: "Messages handled successfully");

    public static readonly Counter<long> Failures = Meter.CreateCounter<long>("messaging.failures", description: "Handler attempts that threw");

    public static readonly Counter<long> Retried = Meter.CreateCounter<long>("messaging.retry.count", description: "Messages sent to the retry topic");

    public static readonly Counter<long> DeadLettered = Meter.CreateCounter<long>("messaging.dlq.count", description: "Messages sent to the dead-letter topic");

    public static readonly Counter<long> ConsumerRestarts = Meter.CreateCounter<long>(
        "messaging.consumer.restarts", description: "Consumers created again because they stayed out of their group");

    public static readonly Histogram<double> HandlerDuration = Meter.CreateHistogram<double>("messaging.handler.duration", unit: "ms", description: "Handler duration");

    /// <summary>Last observed outbox backlog per module (schema), refreshed by each relay.</summary>
    public static readonly ConcurrentDictionary<string, (long Pending, DateTimeOffset? Oldest)> Outbox = new(StringComparer.Ordinal);

    public static readonly ObservableGauge<long> OutboxPending = Meter.CreateObservableGauge(
        "outbox.pending",
        () => Outbox.Select(o => new Measurement<long>(o.Value.Pending, new KeyValuePair<string, object?>("module", o.Key))),
        description: "Unsent outbox rows");

    public static readonly ObservableGauge<double> OutboxOldestAge = Meter.CreateObservableGauge(
        "outbox.oldest_age_seconds",
        () => Outbox.Select(o => new Measurement<double>(
            o.Value.Oldest is { } oldest ? Math.Max(0, (DateTimeOffset.UtcNow - oldest).TotalSeconds) : 0,
            new KeyValuePair<string, object?>("module", o.Key))),
        unit: "s",
        description: "Age of the oldest unsent outbox row");

    /// <summary>Lag of each running consumer group (module), registered by its consume loop.</summary>
    public static readonly ConcurrentDictionary<string, ConsumerLag> Consumers = new(StringComparer.Ordinal);

    public static readonly ObservableGauge<long> ConsumerLagMessages = Meter.CreateObservableGauge(
        "messaging.consumer.lag",
        () => Consumers.Select(c => new Measurement<long>(c.Value.Messages, new KeyValuePair<string, object?>("module", c.Key))),
        description: "Messages the consumer group is behind");

    public static readonly ObservableGauge<double> ConsumerLagSeconds = Meter.CreateObservableGauge(
        "messaging.consumer.lag_seconds",
        () => Consumers.Select(c => new Measurement<double>(c.Value.Seconds, new KeyValuePair<string, object?>("module", c.Key))),
        unit: "s",
        description: "How long the consumer group has been behind (or has not polled)");
}

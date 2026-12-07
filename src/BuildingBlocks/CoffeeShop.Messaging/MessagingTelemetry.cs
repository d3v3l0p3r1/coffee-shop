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

    public static readonly Histogram<double> HandlerDuration = Meter.CreateHistogram<double>("messaging.handler.duration", unit: "ms", description: "Handler duration");
}

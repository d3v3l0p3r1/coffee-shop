using System.Text;
using System.Text.Json;
using CoffeeShop.Messaging;
using Confluent.Kafka;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>Reads a topic from the start, as an outside observer (a group of its own), to check what a module published.</summary>
internal static class KafkaProbe
{
    /// <summary>The payloads of the events of <paramref name="type"/> with key <paramref name="key"/>, waiting up to 20 s for at least one.</summary>
    public static async Task<IReadOnlyList<JsonElement>> EventsAsync(string bootstrap, string topic, string key, string type)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (true)
        {
            var found = Read(bootstrap, topic, key, type);
            if (found.Count > 0 || DateTime.UtcNow > deadline)
            {
                return found;
            }

            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
    }

    private static List<JsonElement> Read(string bootstrap, string topic, string key, string type)
    {
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = $"e2e-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
        var partitions = admin.GetMetadata(topic, TimeSpan.FromSeconds(10)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(topic, p.PartitionId, Offset.Beginning)).ToList();
        consumer.Assign(partitions);
        var found = new List<JsonElement>();
        var eof = new HashSet<int>();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (eof.Count < partitions.Count && DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (result is null)
            {
                continue;
            }

            if (result.IsPartitionEOF)
            {
                eof.Add(result.Partition.Value);
                continue;
            }

            if (result.Message.Key == key
                && result.Message.Headers.TryGetLastBytes(EventHeaders.Type, out var header)
                && Encoding.UTF8.GetString(header) == type)
            {
                found.Add(JsonSerializer.Deserialize<JsonElement>(result.Message.Value));
            }
        }

        return found;
    }

    /// <summary>Every message on every topic of the cluster but its internal ones (retry and dead-letter topics too), as text: key, headers and value.</summary>
    public static IReadOnlyList<string> AllMessages(string bootstrap)
    {
        using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = bootstrap }).Build();
        var topics = admin.GetMetadata(TimeSpan.FromSeconds(10)).Topics.Where(t => !t.Topic.StartsWith("__", StringComparison.Ordinal)).ToList();
        using var consumer = new ConsumerBuilder<string, string>(new ConsumerConfig
        {
            BootstrapServers = bootstrap,
            GroupId = $"e2e-{Guid.NewGuid():N}",
            EnableAutoCommit = false,
            EnablePartitionEof = true,
        }).Build();
        var partitions = topics.SelectMany(t => t.Partitions.Select(p => new TopicPartitionOffset(t.Topic, p.PartitionId, Offset.Beginning))).ToList();
        consumer.Assign(partitions);
        var messages = new List<string>();
        var eof = new HashSet<(string, int)>();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (eof.Count < partitions.Count && DateTime.UtcNow < deadline)
        {
            var result = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (result is null)
            {
                continue;
            }

            if (result.IsPartitionEOF)
            {
                eof.Add((result.Topic, result.Partition.Value));
                continue;
            }

            var headers = string.Join(";", result.Message.Headers.Select(h => $"{h.Key}={Encoding.UTF8.GetString(h.GetValueBytes())}"));
            messages.Add($"{result.Topic} {result.Message.Key} {headers} {result.Message.Value}");
        }

        return messages;
    }
}

using System.Globalization;
using System.Text;
using Confluent.Kafka;

namespace CoffeeShop.Messaging;

/// <summary>One message of a compacted snapshot topic. <see cref="Payload"/> is <see langword="null"/> for a tombstone.</summary>
public sealed record SnapshotMessage(string Key, string? Type, Guid StoreId, string? Payload);

/// <summary>
/// Reads a compacted snapshot topic (e.g. <c>catalog.menu-snapshot.v1</c>) from the beginning up to the end it had
/// when the call started, without a consumer group: how a module builds its local copy before it serves (T18).
/// Messages arrive in partition order; a key's messages are in order. Apply them with a version check, since the live
/// event consumer may apply newer state at the same time.
/// </summary>
public interface ISnapshotReader
{
    /// <summary>Calls <paramref name="apply"/> for every message; returns the number of messages read.</summary>
    Task<int> ReadAsync(string topic, Func<SnapshotMessage, CancellationToken, Task> apply, CancellationToken cancellationToken);
}

internal sealed class KafkaSnapshotReader(KafkaClientFactory clients) : ISnapshotReader
{
    private static readonly TimeSpan MetadataTimeout = TimeSpan.FromSeconds(10);

    public async Task<int> ReadAsync(string topic, Func<SnapshotMessage, CancellationToken, Task> apply, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apply);
        using var admin = clients.CreateAdmin();
        var partitions = admin.GetMetadata(topic, MetadataTimeout).Topics.Single().Partitions
            .Select(p => new TopicPartition(topic, p.PartitionId))
            .ToList();
        using var consumer = clients.CreateConsumer(new ConsumerConfig
        {
            GroupId = clients.ClientId("snapshot"), // assigned partitions only: never joins the group or commits
            EnableAutoCommit = false,
            AutoOffsetReset = AutoOffsetReset.Earliest,
            ClientId = clients.ClientId("snapshot"),
        });

        // Read each partition up to its end offset at the start; later messages reach the live consumer.
        var ends = new Dictionary<int, long>();
        var assigned = new List<TopicPartitionOffset>();
        foreach (var partition in partitions)
        {
            var watermarks = consumer.QueryWatermarkOffsets(partition, MetadataTimeout);
            if (watermarks.High.Value > watermarks.Low.Value)
            {
                ends[partition.Partition.Value] = watermarks.High.Value;
                assigned.Add(new TopicPartitionOffset(partition, Offset.Beginning));
            }
        }

        if (assigned.Count == 0)
        {
            return 0;
        }

        consumer.Assign(assigned);
        var read = 0;
        while (ends.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = consumer.Consume(TimeSpan.FromMilliseconds(500));
            if (result?.Message is null)
            {
                // Compaction can leave gaps; a partition whose position reached its end is done.
                foreach (var (partition, end) in ends.ToList())
                {
                    if (consumer.Position(new TopicPartition(topic, partition)).Value >= end)
                    {
                        ends.Remove(partition);
                    }
                }

                continue;
            }

            var headers = result.Message.Headers;
            await apply(new SnapshotMessage(
                result.Message.Key,
                Header(headers, EventHeaders.Type),
                Guid.TryParse(Header(headers, EventHeaders.StoreId), CultureInfo.InvariantCulture, out var store) ? store : Guid.Empty,
                result.Message.Value), cancellationToken);
            read++;
            if (result.Offset.Value + 1 >= ends.GetValueOrDefault(result.Partition.Value, long.MaxValue))
            {
                ends.Remove(result.Partition.Value);
            }
        }

        consumer.Close();
        return read;
    }

    private static string? Header(Headers headers, string name) =>
        headers.TryGetLastBytes(name, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;
}

using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Messaging;

/// <summary>A partition whose committed offset was moved back.</summary>
public sealed record RewoundPartition(string Topic, int Partition, long? From, long To);

/// <summary>
/// Moves a module's consumer group back to the first message at or after a time on every topic it reads (its event
/// topics and <c>platform.retry.v1</c>), so it handles those messages again. Used after a module's schema was restored
/// to that time (T34, <c>restore-module --rewind-consumers</c>): the restored inbox has forgotten them, and the inbox
/// drops the ones it still knows. Offsets only move back, never forward; a partition with no committed offset is left
/// alone (the group starts there from the beginning anyway).
/// </summary>
/// <remarks>
/// The group must have no active member (the host stopped): Kafka refuses offsets from outside a running group.
/// </remarks>
public sealed partial class ConsumerGroupRewinder
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly KafkaClientFactory _clients;
    private readonly IReadOnlyList<HandlerRegistration> _handlers;
    private readonly ILogger<ConsumerGroupRewinder> _logger;

    internal ConsumerGroupRewinder(KafkaClientFactory clients, IEnumerable<HandlerRegistration> handlers, ILogger<ConsumerGroupRewinder> logger)
    {
        _clients = clients;
        _handlers = [.. handlers];
        _logger = logger;
    }

    /// <summary>Rewinds <paramref name="group"/> to <paramref name="to"/>; returns the partitions that moved.</summary>
    /// <exception cref="InvalidOperationException">No module consumes with this group.</exception>
    /// <exception cref="KafkaException">Kafka refused (for example the group still has members).</exception>
    public Task<IReadOnlyList<RewoundPartition>> RewindAsync(string group, DateTimeOffset to, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<RewoundPartition>>(() => Rewind(group, to), cancellationToken);

    private List<RewoundPartition> Rewind(string group, DateTimeOffset to)
    {
        var topics = _handlers.Where(h => h.ConsumerGroup == group).Select(h => h.Descriptor.Topic).Distinct(StringComparer.Ordinal).ToList();
        if (topics.Count == 0)
        {
            throw new InvalidOperationException($"No module consumes with consumer group '{group}'.");
        }

        topics.Add(RetryHeaders.RetryTopic);
        List<TopicPartition> partitions;
        using (var admin = _clients.CreateAdmin())
        {
            var metadata = admin.GetMetadata(Timeout);
            partitions = [.. metadata.Topics
                .Where(t => topics.Contains(t.Topic))
                .SelectMany(t => t.Partitions.Select(p => new TopicPartition(t.Topic, p.PartitionId)))];
        }

        using var consumer = _clients.CreateConsumer(new ConsumerConfig
        {
            GroupId = group,
            ClientId = _clients.ClientId($"{group}-rewind"),
            EnableAutoCommit = false,
            AllowAutoCreateTopics = false,
        });
        var committed = consumer.Committed(partitions, Timeout).ToDictionary(c => c.TopicPartition, c => c.Offset);
        var atTime = consumer.OffsetsForTimes([.. partitions.Select(p => new TopicPartitionTimestamp(p, new Timestamp(to)))], Timeout);
        var moves = new List<RewoundPartition>();
        var offsets = new List<TopicPartitionOffset>();
        foreach (var found in atTime)
        {
            var target = found.Offset == Offset.End
                ? consumer.QueryWatermarkOffsets(found.TopicPartition, Timeout).High // nothing at or after the time
                : found.Offset;
            if (!committed.TryGetValue(found.TopicPartition, out var current) || current.IsSpecial || current.Value <= target.Value)
            {
                continue;
            }

            offsets.Add(new TopicPartitionOffset(found.TopicPartition, target));
            moves.Add(new RewoundPartition(found.Topic, found.Partition.Value, current.Value, target.Value));
        }

        if (offsets.Count > 0)
        {
            consumer.Commit(offsets);
        }

        consumer.Close();
        LogRewound(_logger, group, to, moves.Count, moves.Sum(m => (m.From ?? m.To) - m.To));
        return moves;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Consumer group {Group} rewound to {Time}: {Partitions} partition(s), {Messages} message(s) to handle again")]
    private static partial void LogRewound(ILogger logger, string group, DateTimeOffset time, int partitions, long messages);
}

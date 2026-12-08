using System.Text;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Messaging;

/// <summary>Which dead letters to replay. Empty criteria match everything.</summary>
public sealed record DeadLetterFilter
{
    /// <summary>Only these <c>ce_id</c>s.</summary>
    public IReadOnlySet<Guid> MessageIds { get; init; } = new HashSet<Guid>();

    /// <summary>Only messages dead-lettered at or after this time.</summary>
    public DateTimeOffset? From { get; init; }

    /// <summary>Only messages dead-lettered before this time.</summary>
    public DateTimeOffset? To { get; init; }

    /// <summary>Only messages that failed in this consumer group (module).</summary>
    public string? Group { get; init; }

    /// <summary>True when no criterion is set.</summary>
    public bool IsEmpty => MessageIds.Count == 0 && From is null && To is null && Group is null;

    internal bool Matches(DeadLetter letter) =>
        (MessageIds.Count == 0 || MessageIds.Contains(letter.MessageId))
        && (From is null || letter.DeadLetteredAt >= From)
        && (To is null || letter.DeadLetteredAt < To)
        && (Group is null || string.Equals(letter.Group, Group, StringComparison.Ordinal));
}

/// <summary>Where a replayed message goes.</summary>
public enum ReplayTarget
{
    /// <summary>
    /// <c>platform.retry.v1</c>, addressed to the consumer group that failed (<c>x-target-group</c>), due at once.
    /// Only that module handles it again; it gets the full in-process and retry-topic cycle.
    /// </summary>
    FailedGroup,

    /// <summary>The origin topic: every consumer group sees it again (idempotent consumers drop the duplicate).</summary>
    OriginTopic,
}

/// <summary>A message found on <c>platform.dlq.v1</c>.</summary>
public sealed record DeadLetter(
    Guid MessageId, string? Type, string? Group, string? OriginTopic, int Partition, long Offset,
    DateTimeOffset DeadLetteredAt, string? ErrorType, string? ErrorMessage);

/// <summary>
/// Reads <c>platform.dlq.v1</c> from the beginning (no consumer group, nothing committed) and republishes the selected
/// messages. Used by <c>tools/DlqReplay</c>; see <c>docs/runbooks/dlq-replay.md</c>.
/// </summary>
public sealed partial class DeadLetterReplayer
{
    private readonly KafkaClientFactory _clients;
    private readonly IKafkaProducer _producer;
    private readonly ILogger<DeadLetterReplayer> _logger;

    internal DeadLetterReplayer(KafkaClientFactory clients, IKafkaProducer producer, ILogger<DeadLetterReplayer> logger)
    {
        _clients = clients;
        _producer = producer;
        _logger = logger;
    }

    /// <summary>Lists the matching dead letters; republishes them unless <paramref name="dryRun"/>.</summary>
    public async Task<IReadOnlyList<DeadLetter>> ReplayAsync(DeadLetterFilter filter, ReplayTarget target, bool dryRun, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(filter);
        var selected = new List<DeadLetter>();
        foreach (var (letter, message) in Read(ct))
        {
            if (!filter.Matches(letter))
            {
                continue;
            }

            selected.Add(letter);
            if (!dryRun)
            {
                await _producer.ProduceAsync(ToReplay(letter, message, target), ct);
                LogReplayed(_logger, letter.MessageId, letter.Group, target);
            }
        }

        return selected;
    }

    internal static OutgoingMessage ToReplay(DeadLetter letter, Message<string, string> message, ReplayTarget target)
    {
        var headers = message.Headers
            .GroupBy(h => h.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => Encoding.UTF8.GetString(g.Last().GetValueBytes()), StringComparer.Ordinal);
        foreach (var key in headers.Keys.Where(k => k is RetryHeaders.Attempt or RetryHeaders.NotBefore or RetryHeaders.ErrorType or RetryHeaders.ErrorMessage).ToList())
        {
            headers.Remove(key);
        }

        if (target == ReplayTarget.OriginTopic)
        {
            foreach (var key in headers.Keys.Where(k => k.StartsWith("x-", StringComparison.Ordinal)).ToList())
            {
                headers.Remove(key);
            }

            return new OutgoingMessage(
                letter.OriginTopic ?? throw new InvalidOperationException($"Dead letter {letter.MessageId} has no {RetryHeaders.OriginTopic} header."),
                message.Key, message.Value, headers);
        }

        if (letter.Group is null)
        {
            throw new InvalidOperationException($"Dead letter {letter.MessageId} has no {RetryHeaders.TargetGroup} header.");
        }

        headers[RetryHeaders.Attempt] = "1";
        return new OutgoingMessage(RetryHeaders.RetryTopic, message.Key, message.Value, headers);
    }

    private IEnumerable<(DeadLetter Letter, Message<string, string> Message)> Read(CancellationToken ct)
    {
        using var admin = _clients.CreateAdmin();
        var partitions = admin.GetMetadata(RetryHeaders.DeadLetterTopic, TimeSpan.FromSeconds(10)).Topics.Single().Partitions
            .Select(p => new TopicPartitionOffset(RetryHeaders.DeadLetterTopic, p.PartitionId, Offset.Beginning))
            .ToList();
        using var consumer = _clients.CreateConsumer(new ConsumerConfig
        {
            GroupId = $"dlq-replay-{Guid.CreateVersion7():N}",
            ClientId = _clients.ClientId("dlq-replay"),
            EnableAutoCommit = false,
            EnablePartitionEof = true,
            AutoOffsetReset = AutoOffsetReset.Earliest,
        });
        consumer.Assign(partitions);
        var finished = new HashSet<int>();
        while (finished.Count < partitions.Count)
        {
            ct.ThrowIfCancellationRequested();
            var result = consumer.Consume(TimeSpan.FromSeconds(2));
            if (result is null)
            {
                continue;
            }

            if (result.IsPartitionEOF)
            {
                finished.Add(result.Partition.Value);
                continue;
            }

            yield return (Describe(result), result.Message);
        }

        consumer.Close();
    }

    private static DeadLetter Describe(ConsumeResult<string, string> result)
    {
        var headers = result.Message.Headers;
        string? Header(string name) => headers.TryGetLastBytes(name, out var bytes) ? Encoding.UTF8.GetString(bytes) : null;
        return new DeadLetter(
            Guid.TryParse(Header(EventHeaders.Id), out var id) ? id : Guid.Empty,
            Header(EventHeaders.Type),
            Header(RetryHeaders.TargetGroup),
            Header(RetryHeaders.OriginTopic),
            result.Partition.Value,
            result.Offset.Value,
            result.Message.Timestamp.UtcDateTime,
            Header(RetryHeaders.ErrorType),
            Header(RetryHeaders.ErrorMessage));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Replayed dead letter {MessageId} of group {Group} to {Target}")]
    private static partial void LogReplayed(ILogger logger, Guid messageId, string? group, ReplayTarget target);
}

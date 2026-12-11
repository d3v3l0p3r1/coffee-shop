using System.Text.Json;

namespace CoffeeShop.Messaging;

/// <summary>
/// Notices a consumer that stays out of its group while a broker is reachable, from the client's statistics
/// (librdkafka <c>statistics.interval.ms</c>): <c>cgrp.state</c> and <c>cgrp.join_state</c>.
/// </summary>
/// <remarks>
/// After a broker freeze the group coordinator can reload its groups while a member is between JoinGroup and SyncGroup;
/// librdkafka then sometimes never finishes the join (seen with cooperative-sticky in the Kafka-outage test of T33),
/// so the consumer polls happily and gets nothing. A member counts as joined when the state is <c>up</c> and the join
/// state <c>steady</c>, also with no partitions (a replica with more replicas than partitions is legitimately idle).
/// Time while no broker is up does not count: the client cannot join then, and recreating it would not help.
/// </remarks>
internal sealed class GroupMembershipWatch(TimeSpan timeout, TimeProvider clock)
{
    private DateTimeOffset? _outSince;

    /// <summary>Last seen <c>state/join_state</c>, for the log.</summary>
    public string State { get; private set; } = "unknown";

    /// <summary>Whether the consumer has been out of its group, with a broker up, for at least the timeout.</summary>
    public bool Stalled => _outSince is { } since && clock.GetUtcNow() - since >= timeout;

    public void Observe(string statistics)
    {
        string? state = null, joinState = null;
        var brokerUp = false;
        try
        {
            using var json = JsonDocument.Parse(statistics);
            var root = json.RootElement;
            if (root.TryGetProperty("cgrp", out var group))
            {
                state = group.TryGetProperty("state", out var s) ? s.GetString() : null;
                joinState = group.TryGetProperty("join_state", out var j) ? j.GetString() : null;
            }

            if (root.TryGetProperty("brokers", out var brokers) && brokers.ValueKind == JsonValueKind.Object)
            {
                brokerUp = brokers.EnumerateObject().Any(b =>
                    b.Value.TryGetProperty("nodeid", out var id) && id.TryGetInt32(out var node) && node >= 0
                    && b.Value.TryGetProperty("state", out var bs) && bs.GetString() == "UP");
            }
        }
        catch (JsonException)
        {
            return; // unreadable statistics say nothing either way
        }

        State = $"{state ?? "?"}/{joinState ?? "?"}";
        if (state is null || (state == "up" && joinState == "steady") || !brokerUp)
        {
            _outSince = null;
            return;
        }

        _outSince ??= clock.GetUtcNow();
    }
}

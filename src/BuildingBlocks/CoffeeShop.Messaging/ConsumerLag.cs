using Confluent.Kafka;

namespace CoffeeShop.Messaging;

/// <summary>
/// How far one consumer group is behind, for the gauges <c>messaging.consumer.lag</c> (messages) and
/// <c>messaging.consumer.lag_seconds</c> (T31). Kafka reports lag in messages; the alert needs time, so a partition's time
/// lag is how long it has been behind since the group was last caught up on it. A consumer loop whose last successful
/// poll is old (stuck handler, dead loop, broker or auth errors) counts as lagging for that long.
/// </summary>
/// <remarks>Written by the consume loop, read by the metrics exporter: every member takes the lock.</remarks>
internal sealed class ConsumerLag(TimeProvider clock)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<TopicPartition, (long Behind, DateTimeOffset Since)> _partitions = [];
    private DateTimeOffset _lastPoll = clock.GetUtcNow();

    /// <summary>A poll returned (a message or nothing) without an error: the loop is alive and can fetch.</summary>
    public void Polled()
    {
        lock (_gate)
        {
            _lastPoll = clock.GetUtcNow();
        }
    }

    /// <summary>A message at <paramref name="offset"/> was handled; <paramref name="highWatermark"/> is the partition's end.</summary>
    public void Consumed(TopicPartition partition, long offset, long highWatermark)
    {
        if (highWatermark < 0)
        {
            return; // the end of the partition is not known yet
        }

        var behind = Math.Max(0, highWatermark - offset - 1);
        lock (_gate)
        {
            if (behind == 0)
            {
                _partitions.Remove(partition);
            }
            else
            {
                var since = _partitions.TryGetValue(partition, out var known) ? known.Since : clock.GetUtcNow();
                _partitions[partition] = (behind, since);
            }
        }
    }

    /// <summary>A poll returned nothing: every partition that is not paused is caught up.</summary>
    public void Idle()
    {
        lock (_gate)
        {
            _partitions.Clear();
        }
    }

    /// <summary>The partition was paused on purpose (a retry not yet due) or revoked: its backlog is not lag.</summary>
    public void Forget(TopicPartition partition)
    {
        lock (_gate)
        {
            _partitions.Remove(partition);
        }
    }

    /// <summary>Messages waiting on the group's partitions.</summary>
    public long Messages
    {
        get
        {
            lock (_gate)
            {
                return _partitions.Values.Sum(p => p.Behind);
            }
        }
    }

    /// <summary>The larger of the oldest backlog's age and the time since the loop last polled.</summary>
    public double Seconds
    {
        get
        {
            var now = clock.GetUtcNow();
            lock (_gate)
            {
                var backlog = _partitions.Count == 0 ? TimeSpan.Zero : now - _partitions.Values.Min(p => p.Since);
                var stalled = now - _lastPoll;
                return Math.Max(0, Math.Max(backlog.TotalSeconds, stalled.TotalSeconds));
            }
        }
    }
}

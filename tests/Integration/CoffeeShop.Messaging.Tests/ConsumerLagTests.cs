using Confluent.Kafka;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Messaging.Tests;

public sealed class ConsumerLagTests
{
    private static readonly TopicPartition P0 = new("ordering.order-events.v1", 0);
    private static readonly TopicPartition P1 = new("ordering.order-events.v1", 1);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_group_that_keeps_up_has_no_lag()
    {
        var lag = new ConsumerLag(_clock);
        lag.Polled();
        lag.Consumed(P0, offset: 41, highWatermark: 42);
        _clock.Advance(TimeSpan.FromMilliseconds(300));

        Assert.Equal(0, lag.Messages);
        Assert.Equal(0.3, lag.Seconds, precision: 3);
    }

    [Fact]
    public void A_backlog_counts_from_when_the_group_fell_behind_until_it_catches_up()
    {
        var lag = new ConsumerLag(_clock);
        lag.Polled();
        lag.Consumed(P0, offset: 10, highWatermark: 20);
        _clock.Advance(TimeSpan.FromSeconds(30));
        lag.Polled();
        lag.Consumed(P0, offset: 11, highWatermark: 25);
        lag.Consumed(P1, offset: 5, highWatermark: 8);
        _clock.Advance(TimeSpan.FromSeconds(45));
        lag.Polled();

        Assert.Equal(13 + 2, lag.Messages);
        Assert.Equal(75, lag.Seconds, precision: 3);

        lag.Consumed(P0, offset: 24, highWatermark: 25);
        Assert.Equal(2, lag.Messages);
        Assert.Equal(45, lag.Seconds, precision: 3);

        lag.Idle();
        Assert.Equal(0, lag.Messages);
        Assert.Equal(0, lag.Seconds, precision: 3);
    }

    [Fact]
    public void A_loop_that_stopped_polling_lags_by_the_time_since_its_last_poll()
    {
        var lag = new ConsumerLag(_clock);
        lag.Polled();
        _clock.Advance(TimeSpan.FromMinutes(3));

        Assert.Equal(0, lag.Messages);
        Assert.Equal(180, lag.Seconds, precision: 3);
    }

    [Fact]
    public void A_paused_partition_and_an_unknown_end_are_not_lag()
    {
        var lag = new ConsumerLag(_clock);
        lag.Consumed(P0, offset: 1, highWatermark: 9);
        lag.Forget(P0);
        lag.Consumed(P1, offset: 1, highWatermark: Offset.Unset.Value);

        Assert.Equal(0, lag.Messages);
    }
}

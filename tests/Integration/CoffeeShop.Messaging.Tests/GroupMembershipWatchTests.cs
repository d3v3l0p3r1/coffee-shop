using Microsoft.Extensions.Time.Testing;

namespace CoffeeShop.Messaging.Tests;

public sealed class GroupMembershipWatchTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero));

    [Fact]
    public void A_member_that_never_finishes_joining_while_the_broker_is_up_is_stalled_after_the_timeout()
    {
        var watch = new GroupMembershipWatch(Timeout, _clock);
        watch.Observe(Stats("up", "wait-join", brokerUp: true));
        _clock.Advance(Timeout - TimeSpan.FromSeconds(1));
        watch.Observe(Stats("up", "wait-join", brokerUp: true));
        Assert.False(watch.Stalled);

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(watch.Stalled);
        Assert.Equal("up/wait-join", watch.State);
    }

    [Fact]
    public void A_steady_member_is_never_stalled_even_without_partitions()
    {
        var watch = new GroupMembershipWatch(Timeout, _clock);
        watch.Observe(Stats("up", "wait-join", brokerUp: true));
        _clock.Advance(TimeSpan.FromSeconds(10));
        watch.Observe(Stats("up", "steady", brokerUp: true, assigned: 0));
        _clock.Advance(Timeout * 3);

        Assert.False(watch.Stalled);
    }

    [Fact]
    public void Time_without_a_broker_does_not_count()
    {
        var watch = new GroupMembershipWatch(Timeout, _clock);
        watch.Observe(Stats("query-coord", "init", brokerUp: false));
        _clock.Advance(Timeout * 2);
        Assert.False(watch.Stalled);

        watch.Observe(Stats("query-coord", "init", brokerUp: true));
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(watch.Stalled);
        _clock.Advance(Timeout);
        Assert.True(watch.Stalled);
    }

    [Fact]
    public void Joining_again_in_time_resets_the_clock()
    {
        var watch = new GroupMembershipWatch(Timeout, _clock);
        watch.Observe(Stats("up", "wait-sync", brokerUp: true));
        _clock.Advance(TimeSpan.FromSeconds(90));
        watch.Observe(Stats("up", "steady", brokerUp: true));
        watch.Observe(Stats("up", "wait-join", brokerUp: true));
        _clock.Advance(TimeSpan.FromSeconds(90));

        Assert.False(watch.Stalled);
    }

    [Fact]
    public void Unreadable_statistics_change_nothing()
    {
        var watch = new GroupMembershipWatch(Timeout, _clock);
        watch.Observe(Stats("up", "wait-join", brokerUp: true));
        _clock.Advance(Timeout);
        watch.Observe("{ not json");

        Assert.True(watch.Stalled);
    }

    // The parts of librdkafka's statistics JSON the watch reads; the bootstrap entry (nodeid -1) never counts.
    private static string Stats(string state, string joinState, bool brokerUp, int assigned = 2) => $$"""
        {
          "name": "coffeeshop.host-barista-test#consumer-1",
          "type": "consumer",
          "brokers": {
            "localhost:9092/bootstrap": { "name": "localhost:9092/bootstrap", "nodeid": -1, "state": "UP" },
            "localhost:9092/1": { "name": "localhost:9092/1", "nodeid": 1, "state": "{{(brokerUp ? "UP" : "CONNECT")}}" }
          },
          "cgrp": { "state": "{{state}}", "stateage": 1000, "join_state": "{{joinState}}", "rebalance_cnt": 3, "assignment_size": {{assigned}} }
        }
        """;
}

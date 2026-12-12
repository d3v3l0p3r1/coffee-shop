using CoffeeShop.Loyalty.Contracts.Events;
using CoffeeShop.Loyalty.Features.Points;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty.Tests;

/// <summary>Earning and reversal (T36 acceptance 1 and 2) against a real Postgres, through the inbox.</summary>
[Trait("Category", "Integration")]
[Collection(LoyaltyAppCollection.Name)]
public sealed class PointsTests(LoyaltyApp loyalty)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_completed_order_earns_one_point_per_dollar_before_tax_once()
    {
        var store = Guid.CreateVersion7();
        var (_, customerId, _) = await loyalty.SignUpAsync();
        var completed = LoyaltyApp.Completed(store, customerId, 4.75m, 8.00m); // net 12.75 → 12 points

        await loyalty.DeliverAsync(completed, customerId);
        await loyalty.DeliverAsync(completed with { }, customerId); // the same order again as a new message

        Assert.Equal(12, await BalanceAsync(customerId));
        var earned = Assert.Single(await loyalty.OutboxAsync<PointsEarned>(customerId));
        Assert.Equal((completed.OrderId, 12, 12, store), (earned.OrderId, earned.Points, earned.Balance, earned.StoreId));
    }

    [Fact]
    public async Task An_order_without_a_customer_earns_nothing()
    {
        var store = Guid.CreateVersion7();
        var completed = LoyaltyApp.Completed(store, customerId: null, 20m);

        await loyalty.DeliverAsync(completed, Guid.Empty);

        Assert.False(await loyalty.WithDbAsync(db => db.Orders.AnyAsync(o => o.OrderId == completed.OrderId, Ct)));
    }

    [Fact]
    public async Task A_refund_takes_back_the_points_of_its_amount_before_tax()
    {
        var store = Guid.CreateVersion7();
        var (_, customerId, _) = await loyalty.SignUpAsync();
        var completed = LoyaltyApp.Completed(store, customerId, 12.75m);
        await loyalty.DeliverAsync(completed, customerId);

        await loyalty.DeliverAsync(LoyaltyApp.Refund(completed, 5.44m, 0.44m), customerId); // 5.00 before tax → 7.75 left → 7
        await loyalty.DeliverAsync(LoyaltyApp.Refund(completed, 8.31m, 0.56m), customerId); // the rest → 0

        Assert.Equal(0, await BalanceAsync(customerId));
        var reversed = await loyalty.OutboxAsync<PointsReversed>(customerId);
        Assert.Equal([(5, 7), (7, 0)], reversed.Select(r => (r.Points, r.Balance)));
        Assert.Equal(await LedgerSumAsync(customerId), await BalanceAsync(customerId));
    }

    [Fact]
    public async Task A_refund_seen_before_the_completion_ends_in_the_same_place()
    {
        var store = Guid.CreateVersion7();
        var (_, customerId, _) = await loyalty.SignUpAsync();
        var completed = LoyaltyApp.Completed(store, customerId, 10m);

        await loyalty.DeliverAsync(LoyaltyApp.Refund(completed, 3.27m, 0.27m), customerId);
        await loyalty.DeliverAsync(completed, customerId);

        Assert.Equal(7, await BalanceAsync(customerId));
        Assert.Empty(await loyalty.OutboxAsync<PointsReversed>(customerId));
        Assert.Equal(7, Assert.Single(await loyalty.OutboxAsync<PointsEarned>(customerId)).Points);
    }

    [Fact]
    public async Task Points_for_an_unknown_customer_are_not_kept()
    {
        var store = Guid.CreateVersion7();
        var stranger = Guid.CreateVersion7();

        await loyalty.DeliverAsync(LoyaltyApp.Completed(store, stranger, 30m), stranger);

        Assert.Equal(0, await BalanceAsync(stranger));
        Assert.Empty(await loyalty.OutboxAsync<PointsEarned>(stranger));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.99, 0)]
    [InlineData(1, 1)]
    [InlineData(12.75, 12)]
    [InlineData(-3, 0)]
    public void Points_round_down_to_whole_dollars(decimal net, int points) =>
        Assert.Equal(points, Ledger.PointsFor(net, rate: 1));

    private Task<int> BalanceAsync(Guid customerId) =>
        loyalty.WithDbAsync(db => db.Balances.Where(b => b.CustomerId == customerId).Select(b => b.Points).SingleOrDefaultAsync(Ct));

    private Task<int> LedgerSumAsync(Guid customerId) =>
        loyalty.WithDbAsync(db => db.PointsEntries.Where(e => e.CustomerId == customerId).SumAsync(e => e.Delta, Ct));
}

using System.Net;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Contracts.Events;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Loyalty.Tests;

/// <summary>Reserve → order → confirm, release and expiry (T36 acceptance 3).</summary>
[Trait("Category", "Integration")]
[Collection(LoyaltyAppCollection.Name)]
public sealed class RewardTests(LoyaltyApp loyalty)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reserve_order_confirm_spends_the_points_once()
    {
        var store = Guid.CreateVersion7();
        var (customer, customerId, _) = await loyalty.SignUpAsync();
        await loyalty.EarnAsync(store, customerId, 60);
        var rewardId = await loyalty.RewardAsync(store, cost: 50);

        var redemption = await loyalty.JsonAsync(customer, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { });
        var redemptionId = redemption.GetProperty("id").GetGuid();
        Assert.Equal("Reserved", redemption.GetProperty("status").GetString());
        var balance = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
        Assert.Equal((60, 10), (balance.GetProperty("points").GetInt32(), balance.GetProperty("availablePoints").GetInt32()));

        using (var again = await loyalty.SendAsync(customer, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { }))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode); // 10 left, the reward costs 50
        }

        var orderId = Guid.CreateVersion7();
        await loyalty.DeliverAsync(LoyaltyApp.Created(store, orderId, customerId, redemptionId), customerId);
        await loyalty.DeliverAsync(LoyaltyApp.Placed(store, orderId, customerId, redemptionId), customerId);

        var dto = await QueryAsync(redemptionId);
        Assert.Equal((RedemptionStatus.Confirmed, orderId), (dto!.Status, dto.OrderId));
        balance = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
        Assert.Equal((10, 10), (balance.GetProperty("points").GetInt32(), balance.GetProperty("availablePoints").GetInt32()));
        var redeemed = Assert.Single(await loyalty.OutboxAsync<RewardRedeemed>(customerId));
        Assert.Equal((redemptionId, rewardId, orderId, 50, 10), (redeemed.RedemptionId, redeemed.RewardId, redeemed.OrderId, redeemed.Points, redeemed.Balance));
    }

    [Fact]
    public async Task A_cancelled_order_gives_the_reward_back()
    {
        var store = Guid.CreateVersion7();
        var (customer, customerId, _) = await loyalty.SignUpAsync();
        await loyalty.EarnAsync(store, customerId, 50);
        var rewardId = await loyalty.RewardAsync(store, cost: 50);
        var redemptionId = (await loyalty.JsonAsync(customer, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { })).GetProperty("id").GetGuid();
        var orderId = Guid.CreateVersion7();
        await loyalty.DeliverAsync(LoyaltyApp.Created(store, orderId, customerId, redemptionId), customerId);
        await loyalty.DeliverAsync(LoyaltyApp.Placed(store, orderId, customerId, redemptionId), customerId);

        await loyalty.DeliverAsync(new OrderCancelled(orderId, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = store }, customerId);

        Assert.Equal(RedemptionStatus.Released, (await QueryAsync(redemptionId))!.Status);
        var balance = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
        Assert.Equal((50, 50), (balance.GetProperty("points").GetInt32(), balance.GetProperty("availablePoints").GetInt32()));
    }

    [Fact]
    public async Task An_abandoned_reservation_is_released_after_15_minutes()
    {
        var store = Guid.CreateVersion7();
        var (customer, customerId, _) = await loyalty.SignUpAsync();
        await loyalty.EarnAsync(store, customerId, 50);
        var rewardId = await loyalty.RewardAsync(store, cost: 50);
        var redemption = await loyalty.JsonAsync(customer, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { });
        var redemptionId = redemption.GetProperty("id").GetGuid();
        Assert.Equal(loyalty.Clock.GetUtcNow().AddMinutes(15), redemption.GetProperty("expiresAt").GetDateTimeOffset());

        await loyalty.Housekeeping.RunAsync(Ct);
        Assert.Equal(RedemptionStatus.Reserved, (await QueryAsync(redemptionId))!.Status); // not yet

        await AgeAsync(redemptionId, TimeSpan.FromMinutes(15));
        await loyalty.Housekeeping.RunAsync(Ct);

        Assert.Equal(RedemptionStatus.Released, (await QueryAsync(redemptionId))!.Status);
        var balance = await loyalty.JsonAsync(customer, HttpMethod.Get, "/api/loyalty/me/balance");
        Assert.Equal(50, balance.GetProperty("availablePoints").GetInt32());
    }

    [Fact]
    public async Task A_reservation_attached_to_an_order_does_not_expire()
    {
        var store = Guid.CreateVersion7();
        var (customer, customerId, _) = await loyalty.SignUpAsync();
        await loyalty.EarnAsync(store, customerId, 50);
        var rewardId = await loyalty.RewardAsync(store, cost: 50);
        var redemptionId = (await loyalty.JsonAsync(customer, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { })).GetProperty("id").GetGuid();
        await loyalty.DeliverAsync(LoyaltyApp.Created(store, Guid.CreateVersion7(), customerId, redemptionId), customerId);

        await AgeAsync(redemptionId, TimeSpan.FromHours(1));
        await loyalty.Housekeeping.RunAsync(Ct);

        Assert.Equal(RedemptionStatus.Reserved, (await QueryAsync(redemptionId))!.Status);
        using var release = await loyalty.SendAsync(customer, HttpMethod.Delete, $"/api/loyalty/redemptions/{redemptionId}");
        Assert.Equal(HttpStatusCode.Conflict, release.StatusCode); // the order owns it now
    }

    [Fact]
    public async Task A_cashier_redeems_for_a_looked_up_customer_of_their_store_only()
    {
        var store = Guid.CreateVersion7();
        var phone = LoyaltyApp.RandomPhone();
        var (_, customerId, _) = await loyalty.SignUpAsync(phone);
        await loyalty.EarnAsync(store, customerId, 40);
        var rewardId = await loyalty.RewardAsync(store, cost: 30);
        var cashier = TestCaller.User(CoffeeShopRoles.Cashier, store);
        var elsewhere = TestCaller.User(CoffeeShopRoles.Cashier, Guid.CreateVersion7());

        var found = await loyalty.JsonAsync(cashier, HttpMethod.Post, "/api/loyalty/customers/lookup", new { phone });
        Assert.Equal(customerId, found.GetProperty("customerId").GetGuid());
        var rewards = await loyalty.JsonAsync(cashier, HttpMethod.Get, "/api/loyalty/rewards");
        Assert.Contains(rewards.EnumerateArray(), r => r.GetProperty("id").GetGuid() == rewardId);

        using (var other = await loyalty.SendAsync(elsewhere, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { customerId }))
        {
            Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        }

        var redemption = await loyalty.JsonAsync(cashier, HttpMethod.Post, $"/api/loyalty/rewards/{rewardId}/redeem", new { customerId });
        Assert.Equal(customerId, redemption.GetProperty("customerId").GetGuid());
        var released = await loyalty.JsonAsync(cashier, HttpMethod.Delete, $"/api/loyalty/redemptions/{redemption.GetProperty("id").GetGuid()}");
        Assert.Equal("Released", released.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Customers_see_the_active_rewards_of_the_store_they_name()
    {
        var store = Guid.CreateVersion7();
        var rewardId = await loyalty.RewardAsync(store, cost: 25);
        var customer = TestCaller.Customer();

        using var unnamed = await loyalty.SendAsync(customer, HttpMethod.Get, "/api/loyalty/rewards");
        var named = await loyalty.JsonAsync(customer, HttpMethod.Get, $"/api/loyalty/rewards?storeId={store}");

        Assert.Equal(HttpStatusCode.BadRequest, unnamed.StatusCode);
        Assert.Equal(rewardId, Assert.Single(named.EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task Reward_changes_are_validated_and_audited()
    {
        var store = Guid.CreateVersion7();
        var manager = TestCaller.User(CoffeeShopRoles.Manager, store);
        using var bad = await loyalty.SendAsync(manager, HttpMethod.Post, "/api/loyalty/admin/rewards", new { name = "Free latte", pointsCost = 0, discountType = "FreeItem" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

        var rewardId = await loyalty.RewardAsync(store, cost: 25);
        await loyalty.JsonAsync(manager, HttpMethod.Put, $"/api/loyalty/admin/rewards/{rewardId}", new
        {
            name = "Free latte",
            pointsCost = 80,
            discountType = "FreeItem",
            menuItemId = Guid.CreateVersion7(),
        });

        var audited = await loyalty.WithDbAsync(db => db.Set<CoffeeShop.Persistence.AuditLogEntry>().CountAsync(a => a.EntityId == rewardId.ToString(), Ct));
        Assert.Equal(2, audited);
    }

    private async Task<RedemptionDto?> QueryAsync(Guid redemptionId)
    {
        await using var scope = loyalty.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ILoyaltyQueries>().GetRedemptionAsync(redemptionId, Ct);
    }

    private Task<int> AgeAsync(Guid redemptionId, TimeSpan by) =>
        loyalty.WithDbAsync(db => db.Redemptions.Where(r => r.Id == redemptionId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ExpiresAt, r => r.ExpiresAt - by).SetProperty(r => r.ReservedAt, r => r.ReservedAt - by), Ct));
}

using System.Net;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Ordering.Features.Orders;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Ordering.Tests;

/// <summary>A reserved loyalty reward applied to an order through <see cref="ILoyaltyQueries"/> (T36 acceptance 3, Ordering side).</summary>
[Trait("Category", "Integration")]
[Collection(OrderingAppCollection.Name)]
public sealed class LoyaltyRedemptionTests(OrderingApp ordering)
{
    private const string Orders = "/api/ordering/orders";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_free_item_reward_takes_one_unit_off_without_a_manager_and_travels_in_the_events()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var customerId = Guid.CreateVersion7();
        var redemption = Reserve(menu.StoreId, customerId, RewardDiscountType.FreeItem, menuItemId: menu.Latte.MenuItemId);
        var body = Example(menu, customerId, redemption.Id);

        using var created = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body);
        var order = await OrderingApp.ReadAsync(created);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal((6.00m, 0m, 14.00m), (order.GetProperty("discountTotal").GetDecimal(), order.GetProperty("taxTotal").GetDecimal(), order.GetProperty("total").GetDecimal()));
        Assert.Equal(redemption.Id, order.GetProperty("loyaltyRedemptionId").GetGuid());
        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var published = Assert.Single(await db.OutboxEventsAsync<OrderCreated>(body.OrderId.ToString(), Ct));
        Assert.Equal((redemption.Id, customerId), (published.LoyaltyRedemptionId, published.CustomerId));
    }

    [Fact]
    public async Task An_amount_reward_is_the_order_discount()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var customerId = Guid.CreateVersion7();
        var redemption = Reserve(menu.StoreId, customerId, RewardDiscountType.Amount, discountValue: 3m);

        using var quote = await ordering.SendAsync(cashier, HttpMethod.Post, $"{Orders}/quote", Example(menu, customerId, redemption.Id));
        var priced = await OrderingApp.ReadAsync(quote);

        Assert.Equal(HttpStatusCode.OK, quote.StatusCode);
        Assert.Equal((3.00m, 17.45m), (priced.GetProperty("discountTotal").GetDecimal(), priced.GetProperty("total").GetDecimal()));
    }

    [Fact]
    public async Task A_reward_that_does_not_fit_the_order_is_refused()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var customerId = Guid.CreateVersion7();
        var now = ordering.Clock.GetUtcNow();
        var cases = new (RedemptionDto Redemption, Guid? CustomerId, HttpStatusCode Expected)[]
        {
            (Reserve(menu.StoreId, customerId, RewardDiscountType.FreeItem, menuItemId: menu.Latte.MenuItemId), Guid.CreateVersion7(), HttpStatusCode.BadRequest),
            (Reserve(menu.StoreId, customerId, RewardDiscountType.FreeItem, menuItemId: menu.Latte.MenuItemId), null, HttpStatusCode.BadRequest),
            (Reserve(Guid.CreateVersion7(), customerId, RewardDiscountType.Amount, discountValue: 1m), customerId, HttpStatusCode.Conflict),
            (Reserve(menu.StoreId, customerId, RewardDiscountType.Amount, discountValue: 1m) with { ExpiresAt = now.AddSeconds(-1) }, customerId, HttpStatusCode.Conflict),
            (Reserve(menu.StoreId, customerId, RewardDiscountType.Amount, discountValue: 1m) with { Status = RedemptionStatus.Released }, customerId, HttpStatusCode.Conflict),
            (Reserve(menu.StoreId, customerId, RewardDiscountType.Amount, discountValue: 1m) with { OrderId = Guid.CreateVersion7() }, customerId, HttpStatusCode.Conflict),
            (Reserve(menu.StoreId, customerId, RewardDiscountType.FreeItem, menuItemId: menu.Mug.MenuItemId), customerId, HttpStatusCode.Conflict),
        };

        foreach (var (redemption, orderCustomer, expected) in cases)
        {
            ordering.Loyalty.Add(redemption);
            using var response = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, Example(menu, customerId, redemption.Id) with { CustomerId = orderCustomer });
            Assert.True(expected == response.StatusCode, $"{redemption}: expected {expected}, got {response.StatusCode}");
        }

        using var unknown = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, Example(menu, customerId, Guid.CreateVersion7()));
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
    }

    [Fact]
    public async Task Without_the_Loyalty_module_a_redemption_is_refused()
    {
        var body = Example(new TestMenu(), Guid.CreateVersion7(), Guid.CreateVersion7());
        using var services = new ServiceCollection().BuildServiceProvider();

        var (redemption, error) = await LoyaltyRewards.CheckAsync(services, body, Guid.CreateVersion7(), DateTimeOffset.UtcNow, Ct);

        Assert.Null(redemption);
        Assert.NotNull(error);
    }

    private RedemptionDto Reserve(Guid storeId, Guid customerId, RewardDiscountType type, decimal? discountValue = null, Guid? menuItemId = null) =>
        ordering.Loyalty.Add(new RedemptionDto(
            Guid.CreateVersion7(), customerId, storeId, Guid.CreateVersion7(), "Reward", RedemptionStatus.Reserved, type, discountValue, menuItemId,
            OrderId: null, ordering.Clock.GetUtcNow().AddMinutes(15)));

    private static CreateOrderRequest Example(TestMenu menu, Guid customerId, Guid redemptionId) => new(
        Guid.CreateVersion7(), ConsumptionMode.ToGo, null, customerId,
        [
            new(Guid.CreateVersion7(), menu.Latte.MenuItemId, "M", 1, [new ModifierRequest(menu.OatMilk, null)], null, null),
            new(Guid.CreateVersion7(), menu.BagelDozen.MenuItemId, "12", 1, [], null, null),
        ],
        null, null, redemptionId);
}

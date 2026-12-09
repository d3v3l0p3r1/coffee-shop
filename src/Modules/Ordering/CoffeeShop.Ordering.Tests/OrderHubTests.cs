using System.Net;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Features.Orders;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;

namespace CoffeeShop.Ordering.Tests;

/// <summary>POS screens get <c>OrderStatusChanged</c> on <c>/hubs/orders</c> within a second (T18 acceptance 6).</summary>
[Trait("Category", "Integration")]
[Collection(OrderingAppCollection.Name)]
public sealed class OrderHubTests(OrderingApp ordering)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pos_device_receives_each_status_change_of_its_store_only()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var received = new List<JsonElement>();
        var signal = new SemaphoreSlim(0);
        await using var pos = Connect(TestCaller.Device(menu.StoreId));
        await using var otherStore = Connect(TestCaller.Device(Guid.CreateVersion7()));
        var otherReceived = 0;
        pos.On<JsonElement>(OrdersHub.StatusChanged, message =>
        {
            lock (received)
            {
                received.Add(message);
            }

            signal.Release();
        });
        otherStore.On<JsonElement>(OrdersHub.StatusChanged, _ => Interlocked.Increment(ref otherReceived));
        await pos.StartAsync(Ct);
        await otherStore.StartAsync(Ct);

        var orderId = Guid.CreateVersion7();
        using var created = await ordering.SendAsync(
            await ordering.StaffAsync(menu.StoreId), HttpMethod.Post, "/api/ordering/orders",
            new CreateOrderRequest(orderId, ConsumptionMode.ToGo, null, null, [new OrderLineRequest(Guid.CreateVersion7(), menu.Mug.MenuItemId, "R", 1, null, null, null)], null, null));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "Pending within 1 s");

        await ordering.DeliverAsync<PaymentSucceeded, OrderStateHandlers>(
            new PaymentSucceeded(Guid.CreateVersion7(), orderId, PaymentMethod.Card, 13.07m, 13.07m, 0m, 0m, "USD", null, null, null, null) { StoreId = menu.StoreId });
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "Paid within 1 s");

        lock (received)
        {
            Assert.Equal(["Pending", "Paid"], received.Select(m => m.GetProperty("status").GetString()));
            Assert.All(received, m => Assert.Equal(orderId.ToString(), m.GetProperty("orderId").GetString()));
            Assert.Equal(1, received[0].GetProperty("orderNumber").GetInt32());
        }

        Assert.Equal(0, otherReceived);
    }

    [Fact]
    public async Task A_menu_change_tells_the_stores_pos_once_after_the_copy_is_updated()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var received = new List<JsonElement>();
        var signal = new SemaphoreSlim(0);
        await using var pos = Connect(TestCaller.Device(menu.StoreId));
        pos.On<JsonElement>(OrdersHub.MenuChangedMethod, message =>
        {
            lock (received)
            {
                received.Add(message);
            }

            signal.Release();
        });
        await pos.StartAsync(Ct);

        // The harness delivers every event twice: the repeat changes nothing and pushes nothing.
        await ordering.DeliverAsync<MenuItemChanged, MenuItemChangedHandler>(menu.Mug with { Version = menu.Mug.Version + 1, Name = "Big mug" });

        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "MenuChanged within 1 s");
        await Task.Delay(300, Ct);
        lock (received)
        {
            Assert.Equal(menu.StoreId.ToString(), Assert.Single(received).GetProperty("storeId").GetString());
        }
    }

    [Fact]
    public async Task The_hub_needs_a_device_or_a_manager()
    {
        await using var cashier = Connect(TestCaller.User(CoffeeShopRoles.Barista, Guid.CreateVersion7()));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => cashier.StartAsync(Ct));

        Assert.Contains("403", error.Message, StringComparison.Ordinal);
    }

    private HubConnection Connect(TestCaller caller)
    {
        var server = ordering.App.GetTestServer();
        return new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, OrdersHub.Path), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(TestIdentity.CreateEntraToken(caller.ObjectId, caller.Roles, caller.StoreId));
            })
            .Build();
    }
}

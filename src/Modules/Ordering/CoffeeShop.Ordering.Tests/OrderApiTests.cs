using System.Diagnostics.Metrics;
using System.Net;
using System.Text.Json;
using CoffeeShop.Barista.Contracts.Events;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Ordering.Features.Orders;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Ordering.Tests;

/// <summary>The order API, the replicas and the state handlers end to end (T18).</summary>
[Trait("Category", "Integration")]
[Collection(OrderingAppCollection.Name)]
public sealed class OrderApiTests(OrderingApp ordering)
{
    private const string Orders = "/api/ordering/orders";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Start_up_bootstraps_the_replicas_from_the_snapshot_and_reports_ready()
    {
        var menu = ordering.SnapshotMenu;
        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var items = await db.MenuItemReplicas.ToListAsync(Ct);
        var health = await ordering.App.Services.GetRequiredService<HealthCheckService>().CheckHealthAsync(c => c.Name == ReplicaHealthCheck.Name, Ct);

        Assert.Equal(1, ordering.Snapshot.Reads);
        Assert.Equal(HealthStatus.Healthy, health.Status);
        Assert.Equal(menu.Items.Count + 1, items.Count);
        Assert.True(items.Single(i => i.MenuItemId == ordering.DeletedItemId).IsDeleted);
        Assert.Equal("Test store", (await db.StoreReplicas.SingleAsync(Ct)).Settings().Name);

        // The same worked example as the unit test, priced from the bootstrapped copy.
        var quote = await QuoteAsync(await ordering.StaffAsync(menu.StoreId), WorkedExample(menu, ConsumptionMode.ToGo));
        Assert.Equal((0.53m, 20.53m), (quote.GetProperty("taxTotal").GetDecimal(), quote.GetProperty("total").GetDecimal()));
    }

    [Fact]
    public async Task Bootstrap_is_skipped_once_replicas_exist()
    {
        var bootstrap = ordering.App.Services.GetServices<IHostedService>().OfType<ReplicaBootstrap>().Single();

        Assert.Equal(0, await bootstrap.RunAsync(Ct));
        Assert.Equal(1, ordering.Snapshot.Reads);
    }

    [Fact]
    public async Task Replica_events_apply_only_newer_versions()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var latte = menu.Latte;

        await ordering.DeliverAsync<MenuItemChanged, MenuItemChangedHandler>(latte with { Name = "Latte v3", Version = 3 });
        await ordering.DeliverAsync<MenuItemChanged, MenuItemChangedHandler>(latte with { Name = "Latte v2", Version = 2 }); // late
        await ordering.DeliverAsync<MenuItemAvailabilityChanged, MenuItemAvailabilityChangedHandler>(
            new MenuItemAvailabilityChanged(latte.MenuItemId, false, AvailabilityReason.Manual, null, 4) { StoreId = menu.StoreId });
        await ordering.DeliverAsync<StoreSettingsChanged, StoreSettingsChangedHandler>(menu.Store() with { Name = "Old name", Version = 0 });

        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var replica = await db.MenuItemReplicas.SingleAsync(r => r.MenuItemId == latte.MenuItemId, Ct);
        Assert.Equal((4L, false, "Latte v3", false), (replica.Version, replica.IsAvailable, replica.Item().Name, replica.Item().IsAvailable));
        Assert.Equal("Test store", (await db.StoreReplicas.SingleAsync(Ct)).Settings().Name);
    }

    [Fact]
    public async Task Quote_and_create_return_the_same_totals_and_create_stores_a_pending_order_with_one_event()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var body = WorkedExample(menu, ConsumptionMode.DineIn, ticketLabel: "Sam");
        using var createdMetric = new MetricCollector<long>(
            ordering.App.Services.GetRequiredService<IMeterFactory>(), OrderingMetrics.MeterName, "ordering.orders_created");

        var quote = await QuoteAsync(cashier, body);
        using var created = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body);
        using var again = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body);
        var order = await OrderingApp.ReadAsync(created);

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        foreach (var field in new[] { "subtotal", "discountTotal", "taxableSubtotal", "exemptSubtotal", "taxRate", "taxTotal", "total" })
        {
            Assert.Equal(quote.GetProperty(field).GetDecimal(), order.GetProperty(field).GetDecimal());
        }

        Assert.Equal((21.78m, "Pending", "Sam", "Server"), (order.GetProperty("total").GetDecimal(), order.GetProperty("status").GetString(), order.GetProperty("ticketLabel").GetString(), order.GetProperty("priceSource").GetString()));
        Assert.Equal(order.GetProperty("orderNumber").GetInt32(), (await OrderingApp.ReadAsync(again)).GetProperty("orderNumber").GetInt32());
        Assert.Equal("Counter", Assert.Single(createdMetric.GetMeasurementSnapshot()).Tags["channel"]); // the replay is not counted

        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var events = await db.OutboxEventsAsync<OrderCreated>(body.OrderId.ToString(), Ct);
        var published = Assert.Single(events);
        Assert.Equal((21.78m, 1.78m, 0.08875m, menu.StoreId), (published.Total, published.TaxTotal, published.TaxRate, published.StoreId));
        Assert.Equal([5.25m, 14.00m], published.Lines.Select(l => l.UnitPrice));
        Assert.Equal("Oat milk", published.Lines[0].Modifiers.Single().Name);
    }

    [Fact]
    public async Task The_same_order_id_with_another_body_is_a_conflict()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var body = WorkedExample(menu, ConsumptionMode.ToGo);

        using var first = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body);
        using var changed = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body with { ConsumptionMode = ConsumptionMode.DineIn });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
    }

    [Fact]
    public async Task Unavailable_items_are_409_with_details_and_invalid_selections_400_and_nothing_is_stored()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var soldOut = Body(ConsumptionMode.ToGo, Line(menu.SoldOut.MenuItemId, "R"), Line(menu.Latte.MenuItemId, "M", new ModifierRequest(menu.Vanilla, null)));
        var invalid = Body(ConsumptionMode.ToGo, Line(menu.Latte.MenuItemId, "M", new ModifierRequest(menu.OatMilk, null), new ModifierRequest(menu.WholeMilk, null)));

        using var unavailable = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, soldOut);
        using var bad = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, invalid);

        Assert.Equal(HttpStatusCode.Conflict, unavailable.StatusCode);
        Assert.Equal(
            [(menu.SoldOut.MenuItemId.ToString(), (string?)null), (menu.Latte.MenuItemId.ToString(), menu.Vanilla.ToString())],
            (await OrderingApp.ReadAsync(unavailable)).GetProperty("unavailableItems").EnumerateArray()
                .Select(u => (u.GetProperty("menuItemId").GetString()!, u.GetProperty("optionId").GetString())));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.True((await OrderingApp.ReadAsync(bad)).GetProperty("errors").TryGetProperty("lines[0].modifiers", out _));

        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        Assert.False(await db.Orders.AnyAsync(Ct));
        await db.ShouldNotHavePublishedAsync<OrderCreated>(soldOut.OrderId.ToString(), Ct);
        await db.ShouldNotHavePublishedAsync<OrderCreated>(invalid.OrderId.ToString(), Ct);
    }

    [Fact]
    public async Task Discounts_need_a_manager_or_an_override_token()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var body = Body(ConsumptionMode.DineIn, Line(menu.Mug.MenuItemId, "R")) with { OrderDiscount = new DiscountRequest(DiscountType.Percent, 50m, "damaged box") };

        using var denied = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, body);
        using var approved = await ordering.SendAsync(await ordering.WithOverrideAsync(cashier), HttpMethod.Post, Orders, body);
        using var manager = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId, CoffeeShopRoles.Manager), HttpMethod.Post, $"{Orders}/quote", body);

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(HttpStatusCode.Created, approved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, manager.StatusCode);
        var order = await OrderingApp.ReadAsync(approved);
        Assert.Equal((6.00m, 6.53m), (order.GetProperty("discountTotal").GetDecimal(), order.GetProperty("total").GetDecimal())); // 6.00 + 0.5325
    }

    [Fact]
    public async Task A_paper_slip_is_priced_on_its_business_date_and_completes_when_paid_without_a_kds_ticket()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var manager = await ordering.StaffAsync(menu.StoreId, CoffeeShopRoles.Manager);
        var recordedAt = ordering.Clock.GetUtcNow().AddHours(-30);
        var body = WorkedExample(menu, ConsumptionMode.ToGo) with { RecordedAt = recordedAt };

        using var cashierTry = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId), HttpMethod.Post, Orders, body);
        using var tooOld = await ordering.SendAsync(manager, HttpMethod.Post, Orders, body with { OrderId = Guid.CreateVersion7(), RecordedAt = ordering.Clock.GetUtcNow().AddHours(-73) });
        using var created = await ordering.SendAsync(manager, HttpMethod.Post, Orders, body);
        var order = await OrderingApp.ReadAsync(created);
        await PayAsync(menu.StoreId, body.OrderId, 20.53m);

        Assert.Equal(HttpStatusCode.Forbidden, cashierTry.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooOld.StatusCode);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(("PaperSlip", OrderCalculator.BusinessDate(menu.Store(), recordedAt).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)),
            (order.GetProperty("priceSource").GetString(), order.GetProperty("businessDate").GetString()));
        Assert.Equal("Completed", await StatusAsync(menu.StoreId, body.OrderId));
        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        await db.ShouldNotHavePublishedAsync<OrderPlaced>(body.OrderId.ToString(), Ct);
        await db.ShouldHavePublishedAsync<OrderCompleted>(body.OrderId.ToString(), Ct);
    }

    [Fact]
    public async Task Payment_then_barista_events_drive_the_order_to_completed_with_one_event_each()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var body = WorkedExample(menu, ConsumptionMode.ToGo, ticketLabel: "Ana");
        using var created = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId), HttpMethod.Post, Orders, body);
        var number = (await OrderingApp.ReadAsync(created)).GetProperty("orderNumber").GetInt32();

        await PayAsync(menu.StoreId, body.OrderId, 20.53m);
        Assert.Equal("Paid", await StatusAsync(menu.StoreId, body.OrderId));
        await ordering.DeliverAsync<OrderInProgress, OrderStateHandlers>(new OrderInProgress(Guid.CreateVersion7(), body.OrderId, null, ordering.Clock.GetUtcNow()) { StoreId = menu.StoreId }, Snapshot(menu.StoreId, body.OrderId));
        Assert.Equal("InProgress", await StatusAsync(menu.StoreId, body.OrderId));
        await ordering.DeliverAsync<OrderReady, OrderStateHandlers>(new OrderReady(Guid.CreateVersion7(), body.OrderId, number, OrderChannel.Counter, null, ordering.Clock.GetUtcNow()) { StoreId = menu.StoreId }, Snapshot(menu.StoreId, body.OrderId));

        Assert.Equal("Completed", await StatusAsync(menu.StoreId, body.OrderId));
        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        var placed = await db.ShouldHavePublishedAsync<OrderPlaced>(body.OrderId.ToString(), Ct);
        Assert.Equal(("Ana", number, 2), (placed.TicketLabel, placed.OrderNumber, placed.Lines.Count));
        Assert.Equal(20.53m, (await db.ShouldHavePublishedAsync<OrderCompleted>(body.OrderId.ToString(), Ct)).Total);
    }

    [Fact]
    public async Task Order_ready_before_in_progress_completes_and_the_late_event_changes_nothing()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var body = WorkedExample(menu, ConsumptionMode.ToGo);
        using var created = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId), HttpMethod.Post, Orders, body);
        await PayAsync(menu.StoreId, body.OrderId, 20.53m);

        await ordering.DeliverAsync<OrderReady, OrderStateHandlers>(new OrderReady(Guid.CreateVersion7(), body.OrderId, 1, OrderChannel.Counter, null, ordering.Clock.GetUtcNow()) { StoreId = menu.StoreId });
        await ordering.DeliverAsync<OrderInProgress, OrderStateHandlers>(new OrderInProgress(Guid.CreateVersion7(), body.OrderId, null, ordering.Clock.GetUtcNow()) { StoreId = menu.StoreId });

        Assert.Equal("Completed", await StatusAsync(menu.StoreId, body.OrderId));
    }

    [Fact]
    public async Task Cancel_rules_pending_by_cashier_paid_by_manager_completed_never()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var pending = await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo));
        var paid = await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo));
        await PayAsync(menu.StoreId, paid, 20.53m);

        using var cancelPending = await ordering.SendAsync(cashier, HttpMethod.Post, $"{Orders}/{pending}/cancel", new { reason = "CancelledByCustomer" });
        using var cancelAgain = await ordering.SendAsync(cashier, HttpMethod.Post, $"{Orders}/{pending}/cancel", new { });
        using var cashierPaid = await ordering.SendAsync(cashier, HttpMethod.Post, $"{Orders}/{paid}/cancel", new { });
        using var managerPaid = await ordering.SendAsync(await ordering.WithOverrideAsync(cashier), HttpMethod.Post, $"{Orders}/{paid}/cancel", new { });

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.OK), (cancelPending.StatusCode, cancelAgain.StatusCode, cashierPaid.StatusCode, managerPaid.StatusCode));
        await using var scope = ordering.Scope(menu.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
        Assert.Equal(new OrderCancelled(pending, OrderCancelReason.CancelledByCustomer, false) { StoreId = menu.StoreId }.WasPaid, (await db.ShouldHavePublishedAsync<OrderCancelled>(pending.ToString(), Ct)).WasPaid);
        Assert.Equal(OrderCancelReason.CancelledByCustomer, (await db.ShouldHavePublishedAsync<OrderCancelled>(pending.ToString(), Ct)).Reason);
        Assert.True((await db.ShouldHavePublishedAsync<OrderCancelled>(paid.ToString(), Ct)).WasPaid);

        var completed = await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo));
        await PayAsync(menu.StoreId, completed, 20.53m);
        await ordering.DeliverAsync<OrderReady, OrderStateHandlers>(new OrderReady(Guid.CreateVersion7(), completed, 1, OrderChannel.Counter, null, ordering.Clock.GetUtcNow()) { StoreId = menu.StoreId });
        using var cancelCompleted = await ordering.SendAsync(await ordering.WithOverrideAsync(cashier), HttpMethod.Post, $"{Orders}/{completed}/cancel", new { });
        Assert.Equal(HttpStatusCode.Conflict, cancelCompleted.StatusCode);
    }

    [Fact]
    public async Task Unpaid_orders_are_cancelled_after_15_minutes_and_a_late_payment_is_reported_for_refund()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var late = await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo));
        var sweeper = ordering.App.Services.GetServices<IHostedService>().OfType<PendingOrderSweeper>().Single();

        ordering.Clock.Advance(TimeSpan.FromMinutes(14));
        await sweeper.SweepAsync(Ct);
        var fresh = await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo));
        Assert.Equal("Pending", await StatusAsync(menu.StoreId, late));
        ordering.Clock.Advance(TimeSpan.FromMinutes(2));
        await sweeper.SweepAsync(Ct);

        Assert.Equal(("Cancelled", "Pending"), (await StatusAsync(menu.StoreId, late), await StatusAsync(menu.StoreId, fresh)));
        await PayAsync(menu.StoreId, late, 20.53m);
        Assert.Equal("Cancelled", await StatusAsync(menu.StoreId, late));
        await using var scope = ordering.Scope(menu.StoreId);
        var cancels = await scope.ServiceProvider.GetRequiredService<OrderingDbContext>().OutboxEventsAsync<OrderCancelled>(late.ToString(), Ct);
        Assert.Equal([(OrderCancelReason.PaymentTimeout, false), (OrderCancelReason.PaymentAfterCancel, true)], cancels.Select(c => (c.Reason, c.WasPaid)));
    }

    [Fact]
    public async Task Order_numbers_count_per_store_and_business_day_and_the_list_pages_by_newest()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await CreateAsync(cashier, WorkedExample(menu, ConsumptionMode.ToGo)));
        }

        using var first = await ordering.SendAsync(cashier, HttpMethod.Get, $"{Orders}?limit=2");
        var page = await OrderingApp.ReadAsync(first);
        using var second = await ordering.SendAsync(cashier, HttpMethod.Get, $"{Orders}?limit=2&cursor={page.GetProperty("nextCursor").GetString()}");
        using var byNumber = await ordering.SendAsync(cashier, HttpMethod.Get, $"{Orders}?number=2&status=Pending");
        using var barista = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId, CoffeeShopRoles.Barista), HttpMethod.Get, $"{Orders}/{ids[0]}");
        using var otherStore = await ordering.SendAsync(await ordering.StaffAsync(Guid.CreateVersion7()), HttpMethod.Get, $"{Orders}/{ids[0]}");

        Assert.Equal([3, 2], page.GetProperty("items").EnumerateArray().Select(o => o.GetProperty("orderNumber").GetInt32()));
        var rest = await OrderingApp.ReadAsync(second);
        Assert.Equal([1], rest.GetProperty("items").EnumerateArray().Select(o => o.GetProperty("orderNumber").GetInt32()));
        Assert.Equal(JsonValueKind.Null, rest.GetProperty("nextCursor").ValueKind);
        Assert.Equal([ids[1].ToString()], (await OrderingApp.ReadAsync(byNumber)).GetProperty("items").EnumerateArray().Select(o => o.GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.OK, barista.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, otherStore.StatusCode);
    }

    [Fact]
    public async Task Order_numbers_wrap_after_999()
    {
        var menu = new TestMenu();
        await ordering.PublishMenuAsync(menu);
        var cashier = await ordering.StaffAsync(menu.StoreId);
        var date = OrderCalculator.BusinessDate(menu.Store(), ordering.Clock.GetUtcNow());
        await using (var scope = ordering.Scope(menu.StoreId))
        {
            var db = scope.ServiceProvider.GetRequiredService<OrderingDbContext>();
            db.OrderNumberCounters.Add(new OrderNumberCounter { StoreId = menu.StoreId, BusinessDate = date, LastNumber = 998 });
            await db.SaveChangesAsync(Ct);
        }

        var numbers = new List<int>();
        for (var i = 0; i < 2; i++)
        {
            using var created = await ordering.SendAsync(cashier, HttpMethod.Post, Orders, WorkedExample(menu, ConsumptionMode.ToGo));
            numbers.Add((await OrderingApp.ReadAsync(created)).GetProperty("orderNumber").GetInt32());
        }

        Assert.Equal([999, 1], numbers);
    }

    [Fact]
    public async Task A_future_tax_rate_is_used_from_its_business_date_on()
    {
        var menu = new TestMenu();
        var tomorrow = OrderCalculator.BusinessDate(menu.Store(), ordering.Clock.GetUtcNow()).AddDays(1);
        await ordering.PublishMenuAsync(menu, menu.Store(new TaxRate(0.08875m, TestMenu.RateStart), new TaxRate(0.09m, tomorrow)));
        var body = Body(ConsumptionMode.DineIn, Line(menu.Mug.MenuItemId, "R"));

        var today = await QuoteAsync(await ordering.StaffAsync(menu.StoreId), body);
        ordering.Clock.Advance(TimeSpan.FromDays(1));
        var next = await QuoteAsync(await ordering.StaffAsync(menu.StoreId), body);

        Assert.Equal((0.08875m, 1.07m), (today.GetProperty("taxRate").GetDecimal(), today.GetProperty("taxTotal").GetDecimal()));
        Assert.Equal((0.09m, 1.08m), (next.GetProperty("taxRate").GetDecimal(), next.GetProperty("taxTotal").GetDecimal()));
    }

    [Fact]
    public async Task Ordering_needs_a_cashier_and_a_store()
    {
        var menu = ordering.SnapshotMenu;
        var body = WorkedExample(menu, ConsumptionMode.ToGo);

        using var device = await ordering.SendAsync(TestCaller.Device(menu.StoreId), HttpMethod.Post, Orders, body);
        using var barista = await ordering.SendAsync(await ordering.StaffAsync(menu.StoreId, CoffeeShopRoles.Barista), HttpMethod.Post, Orders, body);
        using var noStore = await ordering.SendAsync(TestCaller.User(CoffeeShopRoles.Cashier, null), HttpMethod.Post, $"{Orders}/quote", body);
        using var unknownStore = await ordering.SendAsync(await ordering.StaffAsync(Guid.CreateVersion7()), HttpMethod.Post, $"{Orders}/quote", body);

        Assert.Equal(HttpStatusCode.Forbidden, device.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, barista.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noStore.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, unknownStore.StatusCode);
    }

    private static CreateOrderRequest Body(ConsumptionMode mode, params OrderLineRequest[] lines) =>
        new(Guid.CreateVersion7(), mode, null, null, [.. lines], null, null);

    private static OrderLineRequest Line(Guid itemId, string size, params ModifierRequest[] modifiers) =>
        new(Guid.CreateVersion7(), itemId, size, 1, [.. modifiers], null, null);

    private static CreateOrderRequest WorkedExample(TestMenu menu, ConsumptionMode mode, string? ticketLabel = null) =>
        Body(mode, Line(menu.Latte.MenuItemId, "M", new ModifierRequest(menu.OatMilk, null)), Line(menu.BagelDozen.MenuItemId, "12")) with { TicketLabel = ticketLabel };

    private async Task<JsonElement> QuoteAsync(TestCaller caller, CreateOrderRequest body)
    {
        using var response = await ordering.SendAsync(caller, HttpMethod.Post, $"{Orders}/quote", body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await OrderingApp.ReadAsync(response);
    }

    private async Task<Guid> CreateAsync(TestCaller caller, CreateOrderRequest body)
    {
        using var response = await ordering.SendAsync(caller, HttpMethod.Post, Orders, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return body.OrderId;
    }

    private Task PayAsync(Guid storeId, Guid orderId, decimal amount) =>
        ordering.DeliverAsync<PaymentSucceeded, OrderStateHandlers>(
            new PaymentSucceeded(Guid.CreateVersion7(), orderId, PaymentMethod.Card, amount, amount, 0m, 1.00m, "USD", "pi_1", "visa", "4242", null) { StoreId = storeId },
            Snapshot(storeId, orderId));

    /// <summary>What the second delivery must leave unchanged: status and the order's outbox rows.</summary>
    private static Func<IServiceProvider, Task<object?>> Snapshot(Guid storeId, Guid orderId) => async services =>
    {
        var db = services.GetRequiredService<OrderingDbContext>();
        var order = await db.Orders.IgnoreQueryFilters().AsNoTracking().SingleAsync(o => o.Id == orderId && o.StoreId == storeId, Ct);
        var outbox = await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM outbox_messages WHERE message_key = {orderId.ToString()}").ToListAsync(Ct);
        return $"{order.Status} {order.Covered} {outbox.Single()}";
    };

    private async Task<string> StatusAsync(Guid storeId, Guid orderId)
    {
        await using var scope = ordering.Scope(storeId);
        var order = await scope.ServiceProvider.GetRequiredService<OrderingDbContext>().Orders.AsNoTracking().SingleAsync(o => o.Id == orderId, Ct);
        return order.Status.ToString();
    }
}

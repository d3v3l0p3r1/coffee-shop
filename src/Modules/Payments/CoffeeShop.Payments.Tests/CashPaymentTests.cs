using System.Diagnostics;
using System.Net;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Cash payments and the drawer (T24 acceptance 1–5, paper slips of 6): rounding recorded per payment, change and
/// tip, overtip, no drawer, a second drawer, expected and variance, no PSP, paper-slip sales at their original time.
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class CashPaymentTests(PaymentsApp app)
{
    private const string CashPayments = "/api/payments/cash-payments";
    private const string Drawers = "/api/payments/drawer-sessions";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Cash_is_rounded_down_records_change_and_tip_and_publishes_PaymentSucceeded()
    {
        var (storeId, cashier, drawerId) = await OpenDrawerAsync(100.00m);
        var orderId = await app.OrderAsync(storeId, 20.53m);
        var paymentId = Guid.CreateVersion7();

        var watch = Stopwatch.StartNew();
        using var paid = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId, orderId, amountTendered = 25.00m, tipAmount = 0.50m });
        watch.Stop();

        Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync(Ct));
        Assert.True(watch.ElapsedMilliseconds < 500, $"{watch.ElapsedMilliseconds} ms");
        var body = await PaymentsApp.ReadAsync(paid);
        Assert.Equal(("Succeeded", 20.50m, 0.03m, 4.00m, 0.50m), (body.GetProperty("status").GetString(), body.GetProperty("amountCollected").GetDecimal(),
            body.GetProperty("roundingAdjustment").GetDecimal(), body.GetProperty("changeGiven").GetDecimal(), body.GetProperty("tipAmount").GetDecimal()));

        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var succeeded = await db.ShouldHavePublishedAsync<PaymentSucceeded>(orderId.ToString(), Ct);
        Assert.Equal((PaymentMethod.Cash, 20.53m, 20.50m, 0.03m, 0.50m), (succeeded.Method, succeeded.AmountDue, succeeded.AmountCollected, succeeded.RoundingAdjustment, succeeded.TipAmount));
        Assert.Equal(SnapshotStatus.Paid, (await db.OrderSnapshots.SingleAsync(s => s.OrderId == orderId, Ct)).Status);
        var payment = await db.Payments.SingleAsync(p => p.Id == paymentId, Ct);
        Assert.Equal((25.00m, drawerId), (payment.CashTendered, payment.DrawerSessionId));

        // The same request again (a retry after a lost answer) is the same payment.
        using var again = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId, orderId, amountTendered = 25.00m, tipAmount = 0.50m });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal(1, await db.Payments.CountAsync(p => p.OrderId == orderId, Ct));

        // Sale into the drawer = rounded due + tip.
        var drawer = await CurrentAsync(cashier);
        Assert.Equal((21.00m, 121.00m), (drawer.GetProperty("cashSales").GetDecimal(), drawer.GetProperty("expected").GetDecimal()));
    }

    [Fact]
    public async Task Too_little_cash_and_an_overtip_are_rejected()
    {
        var (storeId, cashier, _) = await OpenDrawerAsync(0m);
        var orderId = await app.OrderAsync(storeId, 4.37m); // cash due 4.35

        using var short_ = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 4.30m });
        using var overtip = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 5.00m, tipAmount = 0.70m });
        using var exact = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 4.35m });

        Assert.Equal(HttpStatusCode.BadRequest, short_.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, overtip.StatusCode);
        Assert.Contains("tipAmount", await overtip.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        Assert.Equal(0m, (await PaymentsApp.ReadAsync(exact)).GetProperty("changeGiven").GetDecimal());
    }

    [Fact]
    public async Task Cash_needs_an_open_drawer_and_a_device_gets_only_one()
    {
        var storeId = Guid.CreateVersion7();
        var cashier = await app.CashierAsync(storeId);
        var orderId = await app.OrderAsync(storeId, 3.50m);

        using var noDrawer = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 5m });
        Assert.Equal(HttpStatusCode.Conflict, noDrawer.StatusCode);
        Assert.Equal(DrawerEndpoints.DrawerClosed, (await PaymentsApp.ReadAsync(noDrawer)).GetProperty("type").GetString());

        using var current = await app.SendAsync(cashier, HttpMethod.Get, $"{Drawers}/current");
        Assert.Equal(HttpStatusCode.NotFound, current.StatusCode);

        var first = Guid.CreateVersion7();
        using var opened = await app.SendAsync(cashier, HttpMethod.Post, Drawers, new { id = first, openingFloat = 150m });
        using var repeat = await app.SendAsync(cashier, HttpMethod.Post, Drawers, new { id = first, openingFloat = 150m });
        using var second = await app.SendAsync(cashier, HttpMethod.Post, Drawers, new { id = Guid.CreateVersion7(), openingFloat = 150m });

        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Expected_cash_is_the_float_plus_movements_and_the_close_records_the_variance()
    {
        var (storeId, cashier, drawerId) = await OpenDrawerAsync(100.00m);
        var manager = await (TestCaller.Device(storeId) with { ObjectId = cashier.ObjectId }).WithStaffAsync(app.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Manager, Ct);
        var orderId = await app.OrderAsync(storeId, 9.99m); // cash 9.95
        (await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 10m })).EnsureSuccessStatusCode();

        using var byCashier = await app.SendAsync(cashier, HttpMethod.Post, $"{Drawers}/{drawerId}/movements", new { type = "PaidOut", amount = 5m, reason = "milk" });
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);
        using var noReason = await app.SendAsync(manager, HttpMethod.Post, $"{Drawers}/{drawerId}/movements", new { type = "PaidOut", amount = 5m });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);

        (await app.SendAsync(manager, HttpMethod.Post, $"{Drawers}/{drawerId}/movements", new { type = "PaidOut", amount = 12.40m, reason = "milk" })).EnsureSuccessStatusCode();
        (await app.SendAsync(manager, HttpMethod.Post, $"{Drawers}/{drawerId}/movements", new { type = "PaidIn", amount = 20m, reason = "coins from the bank" })).EnsureSuccessStatusCode();

        var running = await CurrentAsync(cashier);
        Assert.Equal(100.00m + 9.95m - 12.40m + 20m, running.GetProperty("expected").GetDecimal());

        using var closedByCashier = await app.SendAsync(cashier, HttpMethod.Post, $"{Drawers}/{drawerId}/close", new { countedAmount = 117m });
        Assert.Equal(HttpStatusCode.Forbidden, closedByCashier.StatusCode);
        using var closed = await app.SendAsync(manager, HttpMethod.Post, $"{Drawers}/{drawerId}/close", new { countedAmount = 117.00m, notes = "short a quarter and change" });
        var result = await PaymentsApp.ReadAsync(closed);
        Assert.Equal((117.55m, -0.55m), (result.GetProperty("expected").GetDecimal(), result.GetProperty("variance").GetDecimal()));

        var late = await app.OrderAsync(storeId, 2m);
        using var afterClose = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId = late, amountTendered = 2m });
        Assert.Equal(HttpStatusCode.Conflict, afterClose.StatusCode);
    }

    [Fact]
    public async Task An_order_not_yet_known_answers_409_with_Retry_After()
    {
        var (_, cashier, _) = await OpenDrawerAsync(0m);

        using var early = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId = Guid.CreateVersion7(), amountTendered = 5m });

        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), early.Headers.RetryAfter?.Delta);
        Assert.Equal(CardPaymentEndpoints.OrderNotReady, (await PaymentsApp.ReadAsync(early)).GetProperty("type").GetString());
    }

    [Fact]
    public async Task Cash_does_not_depend_on_the_PSP()
    {
        var (storeId, cashier, _) = await OpenDrawerAsync(0m);
        var orderId = await app.OrderAsync(storeId, 6.10m);
        app.Psp.Unavailable = true; // every PSP call fails from here on
        try
        {
            using var paid = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 10m });
            Assert.Equal(HttpStatusCode.Created, paid.StatusCode);
        }
        finally
        {
            app.Psp.Unavailable = false;
        }
    }

    [Fact]
    public async Task A_manager_enters_a_paper_slip_at_its_original_time_and_business_date()
    {
        var (storeId, cashier, drawerId) = await OpenDrawerAsync(0m);
        await app.DeliverAsync<StoreSettingsChanged, StoreSettingsChangedHandler>(new StoreSettingsChanged(
            "Test shop", "America/New_York", "USD", [], [], CashMaxBill: 100m, CashRoundingIncrement: 0.05m, null, null, new TimeOnly(4, 0), Version: 1)
        { StoreId = storeId });
        var manager = await TestCaller.Device(storeId).WithStaffAsync(app.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Manager, Ct);
        var orderId = await app.OrderAsync(storeId, 7.28m);
        var soldAt = app.Clock.GetUtcNow().AddHours(-30);

        using var byCashier = await app.SendAsync(cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 10m, recordedAt = soldAt, drawerSessionId = drawerId });
        using var tooOld = await app.SendAsync(manager, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 10m, recordedAt = soldAt.AddHours(-50), drawerSessionId = drawerId });
        var paymentId = Guid.CreateVersion7();
        using var entered = await app.SendAsync(manager, HttpMethod.Post, CashPayments, new { paymentId, orderId, amountTendered = 10m, recordedAt = soldAt, drawerSessionId = drawerId });

        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooOld.StatusCode);
        Assert.True(entered.StatusCode == HttpStatusCode.Created, await entered.Content.ReadAsStringAsync(Ct));

        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var succeeded = await db.ShouldHavePublishedAsync<PaymentSucceeded>(orderId.ToString(), Ct);
        Assert.Equal(soldAt.UtcDateTime, succeeded.OccurredAt.UtcDateTime, TimeSpan.FromMilliseconds(1));
        var payment = await db.Payments.SingleAsync(p => p.Id == paymentId, Ct);
        Assert.Equal(soldAt.UtcDateTime, payment.CompletedAt!.Value.UtcDateTime, TimeSpan.FromMilliseconds(1)); // Postgres keeps microseconds
        Assert.Equal(7.25m, payment.AmountCollected);
        Assert.Equal(StoreReplica.BusinessDateOf(soldAt, "America/New_York", new TimeOnly(4, 0)), (await db.OrderSnapshots.SingleAsync(s => s.OrderId == orderId, Ct)).BusinessDate);
        Assert.Equal(soldAt.UtcDateTime, (await db.CashMovements.SingleAsync(m => m.PaymentId == paymentId, Ct)).At.UtcDateTime, TimeSpan.FromMilliseconds(1));
    }

    private async Task<(Guid StoreId, TestCaller Cashier, Guid DrawerId)> OpenDrawerAsync(decimal openingFloat)
    {
        var storeId = Guid.CreateVersion7();
        var cashier = await app.CashierAsync(storeId);
        var drawerId = Guid.CreateVersion7();
        using var opened = await app.SendAsync(cashier, HttpMethod.Post, Drawers, new { id = drawerId, openingFloat });
        Assert.True(opened.StatusCode == HttpStatusCode.Created, await opened.Content.ReadAsStringAsync(Ct));
        return (storeId, cashier, drawerId);
    }

    private async Task<System.Text.Json.JsonElement> CurrentAsync(TestCaller caller)
    {
        using var response = await app.SendAsync(caller, HttpMethod.Get, $"{Drawers}/current");
        response.EnsureSuccessStatusCode();
        return await PaymentsApp.ReadAsync(response);
    }
}

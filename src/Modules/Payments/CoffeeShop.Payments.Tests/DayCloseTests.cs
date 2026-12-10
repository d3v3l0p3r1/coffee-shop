using System.Net;
using System.Text;
using System.Text.Json;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Day close (T27 acceptance 1–5 with the fake PSP): a seeded day against hand-calculated figures, close and reopen rules,
/// the PSP reconciliation with a forced mismatch, the tips CSV.
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class DayCloseTests(PaymentsApp app)
{
    private const string DayCloses = "/api/payments/day-closes";
    private const string Drawers = "/api/payments/drawer-sessions";
    private const string CashPayments = "/api/payments/cash-payments";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// Card order 10.18 (tax 0.83, an 18 % tip of 1.83 from the fake PSP); cash order 20.53 (latte 6.00 taxable, bagels
    /// 14.00 exempt, tax 0.53) paid 20.50 after rounding with a 0.20 tip, its latte refunded in cash (6.53, tax 0.53);
    /// card order 5.00 (tax 0.41) cancelled after payment and refunded automatically; an unpaid order cancelled; 5.00 paid
    /// out; drawer float 100, expected 100 + 20.70 − 6.53 − 5.00 = 109.17, counted 109.00.
    /// </summary>
    [Fact]
    public async Task A_seeded_day_closes_with_the_hand_calculated_Z_report_and_tips_export()
    {
        var shop = await ShopAsync();
        var date = Today();
        var drawerId = await OpenDrawerAsync(shop, 100m);

        var card = await app.OrderAsync(shop.StoreId, 10.18m);
        await PayByCardAsync(shop, card);

        var (latte, bagels) = (Line("Latte", 1, 6.00m, taxable: true), Line("Bagel", 2, 14.00m, taxable: false));
        var cash = await app.OrderAsync(shop.StoreId, [latte, bagels]);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId = cash, amountTendered = 25m, tipAmount = 0.20m })).EnsureSuccessStatusCode();
        (await app.SendAsync(shop.Approved, HttpMethod.Post, "/api/payments/refunds", new { refundId = Guid.CreateVersion7(), orderId = cash, lines = new[] { new { lineId = latte.LineId, quantity = 1 } }, reason = "Cold" })).EnsureSuccessStatusCode();

        var cancelledPaid = await app.OrderAsync(shop.StoreId, 5.00m);
        await PayByCardAsync(shop, cancelledPaid);
        await app.DeliverAsync<OrderCancelled, OrderEventHandlers>(new OrderCancelled(cancelledPaid, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = shop.StoreId });
        await WaitAsync(shop.StoreId, db => db.Refunds.AnyAsync(r => r.Id == RefundService.AutomaticRefundId(cancelledPaid) && r.Status == RefundStatus.Succeeded, Ct));

        var unpaid = await app.OrderAsync(shop.StoreId, 3.00m);
        await app.DeliverAsync<OrderCancelled, OrderEventHandlers>(new OrderCancelled(unpaid, OrderCancelReason.CancelledByStaff, WasPaid: false) { StoreId = shop.StoreId });
        (await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/movements", new { type = "PaidOut", amount = 5m, reason = "milk" })).EnsureSuccessStatusCode();
        (await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/close", new { countedAmount = 109.00m })).EnsureSuccessStatusCode();

        using var closed = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.True(closed.StatusCode == HttpStatusCode.Created, await closed.Content.ReadAsStringAsync(Ct));
        var z = (await PaymentsApp.ReadAsync(closed)).GetProperty("report");

        Assert.Equal(
            "orders 3 gross 33.94 discounts 0.00 net 33.94 taxable 19.94 exempt 14.00 tax 1.77 total 35.71",
            $"orders {Int(z, "sales", "ordersCount")} gross {D(z, "sales", "grossSales")} discounts {D(z, "sales", "discounts")} net {D(z, "sales", "netSales")} taxable {D(z, "sales", "taxableSales")} exempt {D(z, "sales", "exemptSales")} tax {D(z, "sales", "taxCollected")} total {D(z, "sales", "totalWithTax")}");
        Assert.Equal(
            "Card 2 15.18 1.83 17.01|Cash 1 20.50 0.20 20.70 card 17.01 cash 20.50 rounding 0.03",
            $"{Methods(z.GetProperty("payments"))} card {D(z, "payments", "cardTotal")} cash {D(z, "payments", "cashCollected")} rounding {D(z, "payments", "cashRounding")}");
        var staff = Assert.Single(z.GetProperty("tips").GetProperty("byStaff").EnumerateArray());
        Assert.Equal(("Sam Lee", 1.83m, 0.20m, 3), (staff.GetProperty("staffName").GetString(), staff.GetProperty("cardTips").GetDecimal(), staff.GetProperty("cashTips").GetDecimal(), staff.GetProperty("ordersCount").GetInt32()));
        Assert.Equal(
            "2 11.53 tax 0.94 tips 0.00 Card 1 5.00 0.00 5.00|Cash 1 6.53 0.00 6.53",
            $"{Int(z, "refunds", "count")} {D(z, "refunds", "amount")} tax {D(z, "refunds", "taxRefunded")} tips {D(z, "refunds", "tipsRefunded")} {Methods(z.GetProperty("refunds"))}");
        Assert.Equal((1, 1), (Int(z, "cancellations", "unpaid"), Int(z, "cancellations", "paid")));
        var drawer = Assert.Single(z.GetProperty("drawers").GetProperty("sessions").EnumerateArray());
        Assert.Equal((20.70m, 6.53m, 5.00m, 109.17m, 109.00m, -0.17m), (drawer.GetProperty("cashSales").GetDecimal(), drawer.GetProperty("cashRefunds").GetDecimal(), drawer.GetProperty("paidOut").GetDecimal(), drawer.GetProperty("expected").GetDecimal(), drawer.GetProperty("counted").GetDecimal(), drawer.GetProperty("variance").GetDecimal()));
        Assert.Equal((true, 17.01m, 17.01m, 0m, 0), (z.GetProperty("psp").GetProperty("checked").GetBoolean(), Dec(z, "psp", "ourCardTotal"), Dec(z, "psp", "pspCardTotal"), Dec(z, "psp", "difference"), z.GetProperty("psp").GetProperty("unmatched").GetArrayLength()));
        Assert.Equal(0.83m, z.GetProperty("netTaxDue").GetDecimal());

        // The tips CSV has the same per-staff totals, in a file Excel opens (UTF-8 with BOM, CRLF).
        using var tips = await app.SendAsync(shop.Manager, HttpMethod.Get, $"/api/payments/exports/tips?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}&format=csv");
        Assert.Equal("text/csv", tips.Content.Headers.ContentType?.MediaType);
        var bytes = await tips.Content.ReadAsByteArrayAsync(Ct);
        Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
        Assert.Equal(
            $"business_date,staff_id,staff_name,card_tips,cash_tips,orders_count\r\n{date:yyyy-MM-dd},{shop.CashierStaff},Sam Lee,1.83,0.20,3\r\n",
            Encoding.UTF8.GetString(bytes[3..]));
    }

    [Fact]
    public async Task Close_waits_for_open_drawers_and_a_closed_day_changes_only_when_an_owner_reopens_it()
    {
        var shop = await ShopAsync();
        var date = Today();
        var drawerId = await OpenDrawerAsync(shop, 50m);
        var first = await app.OrderAsync(shop.StoreId, 4.00m);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId = first, amountTendered = 5m })).EnsureSuccessStatusCode();

        using var refused = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("drawer", (await PaymentsApp.ReadAsync(refused)).GetProperty("reasons")[0].GetString(), StringComparison.Ordinal);
        using var byCashier = await app.SendAsync(shop.Cashier, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);

        (await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/close", new { countedAmount = 54m })).EnsureSuccessStatusCode();
        using var closed = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Created, closed.StatusCode);
        var v1 = await PaymentsApp.ReadAsync(closed);
        var v1Id = v1.GetProperty("id").GetGuid();
        Assert.Equal((1, "Closed", 1), (v1.GetProperty("version").GetInt32(), v1.GetProperty("status").GetString(), Int(v1.GetProperty("report"), "sales", "ordersCount")));

        // Closed: no second close, no drawer reopen; a manager cannot reopen the day.
        using var twice = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        using var drawerAgain = await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/reopen");
        Assert.Equal("https://coffeeshop/problems/day-closed", (await PaymentsApp.ReadAsync(drawerAgain)).GetProperty("type").GetString());
        using var byManager = await app.SendAsync(shop.Manager, HttpMethod.Post, $"{DayCloses}/{v1Id}/reopen", new { reason = "late slip" });
        Assert.Equal(HttpStatusCode.Forbidden, byManager.StatusCode);

        var owner = TestCaller.User(CoffeeShopRoles.Owner, shop.StoreId);
        using var noReason = await app.SendAsync(owner, HttpMethod.Post, $"{DayCloses}/{v1Id}/reopen", new { reason = " " });
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        using var reopened = await app.SendAsync(owner, HttpMethod.Post, $"{DayCloses}/{v1Id}/reopen", new { reason = "Paper slip found" });
        Assert.Equal("Superseded", (await PaymentsApp.ReadAsync(reopened)).GetProperty("status").GetString());

        // A late sale goes in, the day is closed again as version 2; version 1 is kept as it was.
        (await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/reopen")).EnsureSuccessStatusCode();
        var late = await app.OrderAsync(shop.StoreId, 2.00m);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, CashPayments, new { paymentId = Guid.CreateVersion7(), orderId = late, amountTendered = 2m, drawerSessionId = drawerId })).EnsureSuccessStatusCode();
        (await app.SendAsync(shop.Manager, HttpMethod.Post, $"{Drawers}/{drawerId}/close", new { countedAmount = 56m })).EnsureSuccessStatusCode();
        using var again = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        var v2 = await PaymentsApp.ReadAsync(again);
        Assert.Equal((2, 2), (v2.GetProperty("version").GetInt32(), Int(v2.GetProperty("report"), "sales", "ordersCount")));

        using var history = await app.SendAsync(shop.Manager, HttpMethod.Get, $"{DayCloses}?from={date:yyyy-MM-dd}&to={date:yyyy-MM-dd}");
        var versions = (await PaymentsApp.ReadAsync(history)).EnumerateArray().ToList();
        Assert.Equal(["2 Closed 2", "1 Superseded 1"], versions.Select(v => $"{v.GetProperty("version").GetInt32()} {v.GetProperty("status").GetString()} {Int(v.GetProperty("report"), "sales", "ordersCount")}"));

        using var pdf = await app.SendAsync(shop.Manager, HttpMethod.Get, $"{DayCloses}/{v1Id}.pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.Equal("%PDF"u8.ToArray(), (await pdf.Content.ReadAsByteArrayAsync(Ct))[..4]);
    }

    [Fact]
    public async Task A_running_card_payment_blocks_the_close_and_PSP_differences_are_listed()
    {
        var shop = await ShopAsync();
        var date = Today();
        var paid = await app.OrderAsync(shop.StoreId, 8.00m);
        var paymentId = await PayByCardAsync(shop, paid);
        var reference = (await app.PaymentAsync(shop.StoreId, paymentId)).PspReference!;
        using var mismatches = app.Metric("payments.reconciliation_mismatches");
        using var failed = app.Metric("payments.failed");

        var walksAway = await app.OrderAsync(shop.StoreId, 4.14m); // the fake never answers .14
        var running = Guid.CreateVersion7();
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId = running, orderId = walksAway, terminalId = shop.TerminalId })).EnsureSuccessStatusCode();

        // The PSP charged another amount for ours and has a charge we never saw.
        var now = app.Clock.GetUtcNow();
        app.Psp.AddCharge(new PspCharge(reference, 900, shop.StoreId, now));
        app.Psp.AddCharge(new PspCharge($"pi_fake_{Guid.CreateVersion7():N}", 250, shop.StoreId, now));
        app.Psp.AddCharge(new PspCharge($"pi_fake_{Guid.CreateVersion7():N}", 999, Guid.CreateVersion7(), now)); // another store

        using var preview = await app.SendAsync(shop.Manager, HttpMethod.Get, $"{DayCloses}/preview?businessDate={date:yyyy-MM-dd}");
        var body = await PaymentsApp.ReadAsync(preview);
        Assert.Contains("card payment", body.GetProperty("blockers")[0].GetString(), StringComparison.Ordinal);
        var psp = body.GetProperty("report").GetProperty("psp");
        Assert.Equal((8.00m, 11.50m, 3.50m), (psp.GetProperty("ourCardTotal").GetDecimal(), psp.GetProperty("pspCardTotal").GetDecimal(), psp.GetProperty("difference").GetDecimal()));
        Assert.Equal(
            ["Different amount", "Charged at the PSP, not in our records"],
            psp.GetProperty("unmatched").EnumerateArray().Select(u => u.GetProperty("problem").GetString()));
        Assert.Contains(app.Logs, l => l.Contains("card total differs from the PSP", StringComparison.Ordinal));

        using var refused = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Empty(mismatches.GetMeasurementSnapshot()); // previews and refused closes do not count
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, $"/api/payments/terminal-payments/{running}/cancel")).EnsureSuccessStatusCode();
        using var closed = await app.SendAsync(shop.Manager, HttpMethod.Post, DayCloses, new { businessDate = date });
        Assert.Equal(HttpStatusCode.Created, closed.StatusCode);
        Assert.Single(mismatches.GetMeasurementSnapshot());
        Assert.Empty(failed.GetMeasurementSnapshot()); // a cancel on the POS is not a failed payment
    }

    private sealed record Shop(Guid StoreId, TestCaller Cashier, TestCaller Approved, TestCaller Manager, Guid CashierStaff, Guid TerminalId);

    private DateOnly Today() => StoreReplica.BusinessDateOf(app.Clock.GetUtcNow(), "UTC", TimeOnly.MinValue);

    private async Task<Shop> ShopAsync()
    {
        var storeId = Guid.CreateVersion7();
        var cashierStaff = Guid.CreateVersion7();
        var managerStaff = Guid.CreateVersion7();
        app.Catalog.Names[cashierStaff] = "Sam Lee";
        var cashier = await TestCaller.Device(storeId).WithStaffAsync(app.Tokens, cashierStaff, CoffeeShopRoles.Cashier, Ct);
        var approved = cashier with { OverrideToken = (await app.Tokens.IssueAsync(managerStaff, CoffeeShopRoles.Manager, storeId, cashier.ObjectId, Ct)).Token };
        var manager = await (TestCaller.Device(storeId) with { ObjectId = cashier.ObjectId }).WithStaffAsync(app.Tokens, managerStaff, CoffeeShopRoles.Manager, Ct);
        return new Shop(storeId, cashier, approved, manager, cashierStaff, await app.TerminalAsync(storeId));
    }

    private async Task<Guid> OpenDrawerAsync(Shop shop, decimal openingFloat)
    {
        var id = Guid.CreateVersion7();
        using var opened = await app.SendAsync(shop.Cashier, HttpMethod.Post, Drawers, new { id, openingFloat });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        return id;
    }

    private async Task<Guid> PayByCardAsync(Shop shop, Guid orderId)
    {
        var paymentId = Guid.CreateVersion7();
        using var started = await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId = shop.TerminalId });
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(PaymentStatus.Succeeded, (await app.PaymentAsync(shop.StoreId, paymentId, p => p.Status != PaymentStatus.Processing)).Status);
        return paymentId;
    }

    private async Task WaitAsync(Guid storeId, Func<PaymentsDbContext, Task<bool>> done)
    {
        for (var i = 0; i < 200; i++)
        {
            await using var scope = app.Scope(storeId);
            if (await done(scope.ServiceProvider.GetRequiredService<PaymentsDbContext>()))
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("Timed out.");
    }

    private static decimal Dec(JsonElement z, string section, string name) => z.GetProperty(section).GetProperty(name).GetDecimal();

    private static string D(JsonElement z, string section, string name) => Dec(z, section, name).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static int Int(JsonElement z, string section, string name) => z.GetProperty(section).GetProperty(name).GetInt32();

    private static string Methods(JsonElement section) => string.Join("|", section.GetProperty("byMethod").EnumerateArray().Select(m =>
        $"{m.GetProperty("method").GetString()} {m.GetProperty("count").GetInt32()} {m.GetProperty("amount").GetDecimal():0.00} {m.GetProperty("tips").GetDecimal():0.00} {m.GetProperty("total").GetDecimal():0.00}"));

    private static OrderLine Line(string name, int quantity, decimal total, bool taxable) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), name, "M", quantity, total / quantity, [], total,
        taxable ? TaxCategory.PreparedFoodAndDrink : TaxCategory.PackagedGroceryFood, taxable, null, Station.Bar, null);
}

using System.Net;
using System.Text.Json;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>
/// T33 end-to-end scenario 7: a whole business day in one shop (the flows of scenarios 1 to 5), the drawer counted and
/// closed, then the day closed. The Z report must equal the hand-calculated golden values below, including the card
/// total checked against the (fake) PSP.
/// </summary>
[Trait("Category", "Integration")]
public sealed class DayCloseScenarioTests(AspireFixture aspire)
{
    [Fact]
    public async Task S7_the_day_closes_with_the_golden_z_report()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E day");

        // A: card to go, 5.18 + 0.93 tip on the reader, through the barista display to completed.
        var a = await PlacedAsync(shop, shop.Line("Flat white"));
        await PaidAsync(shop.PayByCardAsync(a));
        var ticket = (await shop.TicketAsync(a, "New")).GetProperty("id").GetGuid();
        await E2EShop.SendAsync(shop.Kds, HttpMethod.Post, $"/api/barista/tickets/{ticket}/start");
        await E2EShop.SendAsync(shop.Kds, HttpMethod.Post, $"/api/barista/tickets/{ticket}/ready");
        await shop.OrderAsync(a, "Completed");

        // B: cash, 10.08 rounded down to 10.05, 20.00 tendered, 1.00 cash tip.
        var b = await PlacedAsync(shop, shop.Line("Latte"), shop.Line("Flat white"));
        await shop.PayCashAsync(b, 20.00m, 1.00m);

        // C: 4.13 declined on the card, then cash 4.10 (5.00 tendered).
        var c = await PlacedAsync(shop, shop.Line("Cortado"));
        Assert.Equal("Failed", (await shop.PayByCardAsync(c)).GetProperty("status").GetString());
        await shop.PayCashAsync(c, 5.00m);

        // D: cancelled before payment.
        var d = await PlacedAsync(shop, shop.Line("Latte"));
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/ordering/orders/{d}/cancel", new { reason = "CancelledByCustomer" });

        // E: card 4.90, then cancelled: refunded automatically on the card.
        var e = await PlacedAsync(shop, shop.Line("Latte"));
        await PaidAsync(shop.PayByCardAsync(e));
        await shop.OrderAsync(e, "Paid");
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/ordering/orders/{e}/cancel", new { reason = "CancelledByCustomer" });
        await shop.RefundsAsync(e);

        // F: card 10.08, the latte refunded (4.50 + 0.40 tax).
        var latte = Guid.CreateVersion7();
        var f = await PlacedAsync(shop, shop.Line("Latte", lineId: latte), shop.Line("Flat white"));
        await PaidAsync(shop.PayByCardAsync(f));
        await shop.OrderAsync(f, "Paid");
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/payments/refunds", new
        {
            refundId = Guid.CreateVersion7(),
            orderId = f,
            lines = new[] { new { lineId = latte, quantity = 1 } },
            refundTip = false,
            reason = "Spilled",
        });
        await shop.RefundsAsync(f);
        await shop.OrderAsync(d, "Cancelled");
        await shop.OrderAsync(e, "Cancelled");

        // An open drawer blocks the close; count it (exactly the expected 115.15) and close it, then close the day.
        var blocked = await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/payments/day-closes", new { }, HttpStatusCode.Conflict);
        Assert.Contains("drawer", blocked.GetProperty("detail").GetString(), StringComparison.Ordinal);
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/payments/drawer-sessions/{shop.DrawerId}/close", new { countedAmount = 115.15m });
        var close = await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/payments/day-closes", new { }, HttpStatusCode.Created);
        var z = close.GetProperty("report");

        // Golden values, by hand: A 4.76+0.42, B 9.26+0.82, C 3.79+0.34, E 4.50+0.40, F 9.26+0.82 (D was never paid).
        var sales = z.GetProperty("sales");
        Assert.Equal(
            (5, 31.57m, 0m, 31.57m, 31.57m, 0m, 2.80m, 34.37m),
            (sales.GetProperty("ordersCount").GetInt32(), Dec(sales, "grossSales"), Dec(sales, "discounts"), Dec(sales, "netSales"), Dec(sales, "taxableSales"),
                Dec(sales, "exemptSales"), Dec(sales, "taxCollected"), Dec(sales, "totalWithTax")));

        // Card: A 5.18 + E 4.90 + F 10.08 = 20.16 plus the 0.93 tip; cash: B 10.05 + C 4.10 = 14.15 plus the 1.00 tip; rounding 0.03 + 0.03.
        var payments = z.GetProperty("payments");
        Assert.Equal((21.09m, 14.15m, 0.06m), (Dec(payments, "cardTotal"), Dec(payments, "cashCollected"), Dec(payments, "cashRounding")));
        Assert.Equal(
            ["Card 3 20.16 0.93 21.09", "Cash 2 14.15 1.00 15.15"],
            payments.GetProperty("byMethod").EnumerateArray().Select(Method));

        var tips = z.GetProperty("tips");
        Assert.Equal((0.93m, 1.00m, 1.93m), (Dec(tips, "cardTips"), Dec(tips, "cashTips"), Dec(tips, "total")));
        var staff = Assert.Single(tips.GetProperty("byStaff").EnumerateArray());
        Assert.Equal(("Maria E2E", 5), (staff.GetProperty("staffName").GetString(), staff.GetProperty("ordersCount").GetInt32()));

        // Refunds: E in full (4.90, tax 0.40) and the latte of F (4.90, tax 0.40), both by card.
        var refunds = z.GetProperty("refunds");
        Assert.Equal(
            (2, 9.80m, 0.80m, 0m, 9.80m, 0),
            (refunds.GetProperty("count").GetInt32(), Dec(refunds, "amount"), Dec(refunds, "taxRefunded"), Dec(refunds, "tipsRefunded"), Dec(refunds, "total"),
                refunds.GetProperty("pendingCount").GetInt32()));
        Assert.Equal(["Card 2 9.80 0.00 9.80"], refunds.GetProperty("byMethod").EnumerateArray().Select(Method));

        var cancellations = z.GetProperty("cancellations");
        Assert.Equal((1, 1), (cancellations.GetProperty("unpaid").GetInt32(), cancellations.GetProperty("paid").GetInt32()));

        // Drawer: 100.00 float + B 11.05 (with the tip) + C 4.10.
        var drawers = z.GetProperty("drawers");
        Assert.Equal((115.15m, 115.15m, 0m), (Dec(drawers, "expected"), Dec(drawers, "counted"), Dec(drawers, "variance")));
        var drawer = Assert.Single(drawers.GetProperty("sessions").EnumerateArray());
        Assert.Equal((100.00m, 15.15m, 0m), (Dec(drawer, "openingFloat"), Dec(drawer, "cashSales"), Dec(drawer, "cashRefunds")));

        var psp = z.GetProperty("psp");
        Assert.True(psp.GetProperty("checked").GetBoolean(), psp.GetProperty("error").ToString());
        Assert.Equal((21.09m, 21.09m, 0m, 0), (Dec(psp, "ourCardTotal"), Dec(psp, "pspCardTotal"), Dec(psp, "difference"), psp.GetProperty("unmatched").GetArrayLength()));
        Assert.Equal(2.00m, Dec(z, "netTaxDue")); // 2.80 collected − 0.80 refunded

        // Closed means closed: a second close is refused.
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/payments/day-closes", new { }, HttpStatusCode.Conflict);
    }

    private static async Task<Guid> PlacedAsync(E2EShop shop, params object[] lines) =>
        (await shop.PlaceAsync("ToGo", lines)).GetProperty("id").GetGuid();

    private static async Task PaidAsync(Task<JsonElement> payment) =>
        Assert.Equal("Succeeded", (await payment).GetProperty("status").GetString());

    private static decimal Dec(JsonElement element, string name) => element.GetProperty(name).GetDecimal();

    private static string Method(JsonElement m) => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"{m.GetProperty("method").GetString()} {m.GetProperty("count").GetInt32()} {Dec(m, "amount"):0.00} {Dec(m, "tips"):0.00} {Dec(m, "total"):0.00}");
}

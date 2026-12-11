using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.Testing;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>
/// T33 end-to-end scenarios 1 to 6 on the whole local system (Kafka, Postgres, migrate, host) with the fake PSP. Each
/// scenario opens a shop of its own (<see cref="E2EShop"/>) and drives it only through the HTTP APIs, the way the POS,
/// the barista display and the back office do; the modules talk to each other over Kafka as in production. Scenario 7
/// (day close with golden values) is <see cref="DayCloseScenarioTests"/>. Inventory is deferred to phase 2 (decision D2), so
/// stock deduction (1) and depletion (6) are covered by the manual availability toggle ("86") instead.
/// </summary>
[Trait("Category", "Integration")]
public sealed class CounterScenarioTests(AspireFixture aspire)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task S1_card_order_with_a_tip_goes_through_the_barista_display_to_completed()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E card");
        var order = await shop.PlaceAsync("ToGo", shop.Line("Flat white"));
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal((4.76m, 0.42m, 5.18m), Totals(order));

        var payment = await shop.PayByCardAsync(orderId);
        Assert.Equal("Succeeded", payment.GetProperty("status").GetString());
        Assert.Equal((5.18m, 0.93m), (payment.GetProperty("amountCollected").GetDecimal(), payment.GetProperty("tipAmount").GetDecimal())); // 18 % tip on the reader
        await shop.OrderAsync(orderId, "Paid");

        var ticket = await shop.TicketAsync(orderId, "New");
        var ticketId = ticket.GetProperty("id").GetGuid();
        await E2EShop.SendAsync(shop.Kds, HttpMethod.Post, $"/api/barista/tickets/{ticketId}/start");
        await shop.OrderAsync(orderId, "InProgress");
        await E2EShop.SendAsync(shop.Kds, HttpMethod.Post, $"/api/barista/tickets/{ticketId}/ready");

        var completed = await shop.OrderAsync(orderId, "Completed"); // OrderCompleted after the barista's Ready
        Assert.Equal(5.18m, completed.GetProperty("amountPaid").GetDecimal());
        var events = await KafkaProbe.EventsAsync(await BootstrapAsync(), "ordering.order-events.v1", orderId.ToString(), "coffeeshop.ordering.OrderCompleted.v1");
        Assert.Single(events);
    }

    [Fact]
    public async Task S2_cash_order_is_rounded_down_with_a_cash_tip_and_the_receipt_shows_it()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E cash");
        var order = await shop.PlaceAsync("ToGo", shop.Line("Latte"), shop.Line("Flat white"));
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal((9.26m, 0.82m, 10.08m), Totals(order));

        var payment = await shop.PayCashAsync(orderId, tendered: 20.00m, tip: 1.00m);
        Assert.Equal(
            (10.05m, 0.03m, 1.00m, 20.00m, 8.95m),
            (payment.GetProperty("amountCollected").GetDecimal(), payment.GetProperty("roundingAdjustment").GetDecimal(), payment.GetProperty("tipAmount").GetDecimal(),
                payment.GetProperty("cashTendered").GetDecimal(), payment.GetProperty("changeGiven").GetDecimal()));
        await shop.OrderAsync(orderId, "Paid");

        var receipt = await E2EShop.UntilAsync(async () =>
        {
            var receipts = await shop.Pos.GetFromJsonAsync<JsonElement>($"/api/payments/receipts/{orderId}", Ct);
            return receipts.GetArrayLength() > 0 ? receipts[0] : null;
        });
        var document = receipt.GetProperty("document");
        var paid = document.GetProperty("payment");
        Assert.Equal("Sale", receipt.GetProperty("kind").GetString());
        Assert.Equal("E2E cash", document.GetProperty("store").GetProperty("name").GetString());
        Assert.Equal(2, document.GetProperty("lines").GetArrayLength());
        Assert.Equal((9.26m, 0.82m, 10.08m, 1.00m), (document.GetProperty("subtotal").GetDecimal(), document.GetProperty("tax").GetDecimal(), document.GetProperty("total").GetDecimal(), document.GetProperty("tip").GetDecimal()));
        Assert.Equal(
            ("Cash", -0.03m, 11.05m, 20.00m, 8.95m), // paid = the rounded 10.05 plus the 1.00 tip
            (paid.GetProperty("method").GetString(), paid.GetProperty("cashRounding").GetDecimal(), paid.GetProperty("amountPaid").GetDecimal(),
                paid.GetProperty("tendered").GetDecimal(), paid.GetProperty("change").GetDecimal()));

        var drawer = await shop.Pos.GetFromJsonAsync<JsonElement>("/api/payments/drawer-sessions/current", Ct);
        Assert.Equal(E2EShop.OpeningFloat + 11.05m, drawer.GetProperty("expected").GetDecimal()); // 10.05 for the order + 1.00 tip
    }

    [Fact]
    public async Task S3_a_declined_card_leaves_the_order_open_and_cash_pays_it()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E declined");
        var order = await shop.PlaceAsync("ToGo", shop.Line("Cortado"));
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal(4.13m, order.GetProperty("total").GetDecimal());

        var declined = await shop.PayByCardAsync(orderId);
        Assert.Equal(("Failed", "Declined"), (declined.GetProperty("status").GetString(), declined.GetProperty("failureReason").GetString()));
        var failed = await KafkaProbe.EventsAsync(await BootstrapAsync(), "payments.payment-events.v1", orderId.ToString(), "coffeeshop.payments.PaymentFailed.v1");
        Assert.Single(failed);
        Assert.Equal("Pending", (await shop.Pos.GetFromJsonAsync<JsonElement>($"/api/ordering/orders/{orderId}", Ct)).GetProperty("status").GetString());

        var cash = await shop.PayCashAsync(orderId, tendered: 5.00m);
        Assert.Equal((4.10m, 0.90m), (cash.GetProperty("amountCollected").GetDecimal(), cash.GetProperty("changeGiven").GetDecimal()));
        await shop.OrderAsync(orderId, "Paid");
        await shop.TicketAsync(orderId, "New");
    }

    [Fact]
    public async Task S4_cancelling_an_unpaid_order_needs_no_refund_and_cancelling_a_paid_one_refunds_the_card()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E cancel");
        var unpaid = (await shop.PlaceAsync("DineIn", shop.Line("Latte"))).GetProperty("id").GetGuid();
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/ordering/orders/{unpaid}/cancel", new { reason = "CancelledByCustomer" });
        await shop.OrderAsync(unpaid, "Cancelled");

        var paid = (await shop.PlaceAsync("ToGo", shop.Line("Latte"))).GetProperty("id").GetGuid();
        Assert.Equal("Succeeded", (await shop.PayByCardAsync(paid)).GetProperty("status").GetString());
        await shop.OrderAsync(paid, "Paid");
        await shop.TicketAsync(paid, "New");
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, $"/api/ordering/orders/{paid}/cancel", new { reason = "CancelledByCustomer" });
        await shop.OrderAsync(paid, "Cancelled");

        var refund = Assert.Single((await shop.RefundsAsync(paid)).EnumerateArray());
        Assert.Equal(
            ("Succeeded", "Card", true, 4.90m, 0.40m),
            (refund.GetProperty("status").GetString(), refund.GetProperty("method").GetString(), refund.GetProperty("isAutomatic").GetBoolean(),
                refund.GetProperty("total").GetDecimal(), refund.GetProperty("taxRefunded").GetDecimal()));
        Assert.Equal(0, (await shop.Pos.GetFromJsonAsync<JsonElement>($"/api/payments/refunds?orderId={unpaid}", Ct)).GetArrayLength());
        await shop.TicketAsync(paid, "Cancelled"); // the barista display strikes it through
    }

    [Fact]
    public async Task S5_a_partial_refund_of_one_line_publishes_RefundIssued()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E refund");
        var latteLine = Guid.CreateVersion7();
        var order = await shop.PlaceAsync("ToGo", shop.Line("Latte", lineId: latteLine), shop.Line("Flat white"));
        var orderId = order.GetProperty("id").GetGuid();
        Assert.Equal(10.08m, order.GetProperty("total").GetDecimal());
        Assert.Equal("Succeeded", (await shop.PayByCardAsync(orderId)).GetProperty("status").GetString());
        await shop.OrderAsync(orderId, "Paid");

        var refundId = Guid.CreateVersion7();
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Post, "/api/payments/refunds", new
        {
            refundId,
            orderId,
            lines = new[] { new { lineId = latteLine, quantity = 1 } },
            refundTip = false,
            reason = "Wrong milk",
        }, HttpStatusCode.Created);

        var refund = Assert.Single((await shop.RefundsAsync(orderId)).EnumerateArray());
        Assert.Equal(("Succeeded", 4.50m, 0.40m, 4.90m), (refund.GetProperty("status").GetString(), refund.GetProperty("amount").GetDecimal() - refund.GetProperty("taxRefunded").GetDecimal(), refund.GetProperty("taxRefunded").GetDecimal(), refund.GetProperty("total").GetDecimal()));
        var issued = Assert.Single(await KafkaProbe.EventsAsync(await BootstrapAsync(), "payments.payment-events.v1", orderId.ToString(), "coffeeshop.payments.RefundIssued.v1"));
        Assert.Equal(refundId, issued.GetProperty("refundId").GetGuid());
        Assert.Equal((4.90m, 0.40m), (issued.GetProperty("amount").GetDecimal(), issued.GetProperty("taxRefunded").GetDecimal()));
        Assert.Equal(latteLine, Assert.Single(issued.GetProperty("lines").EnumerateArray()).GetProperty("lineId").GetGuid());
        Assert.Equal(shop.ManagerId, issued.GetProperty("issuedByStaffId").GetGuid());
    }

    [Fact]
    public async Task S6_an_item_taken_off_is_unavailable_on_the_menu_and_to_orders_and_comes_back_when_restocked()
    {
        using var shop = await E2EShop.OpenAsync(aspire.App, "E2E 86");
        await shop.PlaceAsync("ToGo", shop.Line("Cortado")); // the menu copy has arrived
        var cortado = shop.Item("Cortado");

        // Inventory is deferred: the cashier marks it sold out ("86") instead of stock running out.
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Patch, $"/api/catalog/admin/items/{cortado}/availability", new { isAvailable = false, reason = "Out of oat milk" });
        Assert.False(await AvailableOnMenuAsync(shop, cortado));
        var refused = await E2EShop.UntilAsync(async () =>
        {
            using var quote = await shop.Pos.PostAsJsonAsync("/api/ordering/orders/quote", new { orderId = Guid.CreateVersion7(), consumptionMode = "ToGo", lines = new[] { shop.Line("Cortado") } }, Ct);
            return quote.StatusCode == HttpStatusCode.Conflict ? await quote.Content.ReadFromJsonAsync<JsonElement>(Ct) : null;
        });
        Assert.Equal(cortado, refused.GetProperty("unavailableItems")[0].GetProperty("menuItemId").GetGuid());

        // Delivery: back on.
        await E2EShop.SendAsync(shop.Pos, HttpMethod.Patch, $"/api/catalog/admin/items/{cortado}/availability", new { isAvailable = true });
        Assert.True(await AvailableOnMenuAsync(shop, cortado));
        await shop.PlaceAsync("ToGo", shop.Line("Cortado"));
    }

    private static async Task<bool> AvailableOnMenuAsync(E2EShop shop, Guid itemId)
    {
        var menu = await shop.Pos.GetFromJsonAsync<JsonElement>("/api/catalog/menu", Ct);
        return menu.GetProperty("categories").EnumerateArray().SelectMany(c => c.GetProperty("items").EnumerateArray())
            .Single(i => i.GetProperty("id").GetGuid() == itemId).GetProperty("isAvailable").GetBoolean();
    }

    private static (decimal Subtotal, decimal Tax, decimal Total) Totals(JsonElement order) =>
        (order.GetProperty("subtotal").GetDecimal(), order.GetProperty("taxTotal").GetDecimal(), order.GetProperty("total").GetDecimal());

    private async Task<string> BootstrapAsync() => (await aspire.App.GetConnectionStringAsync("kafka", Ct))!;
}

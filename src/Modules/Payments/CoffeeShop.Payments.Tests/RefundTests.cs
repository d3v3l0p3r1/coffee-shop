using System.Net;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Refunds (T25 acceptance 1, 3–5 with the fake PSP): a full card refund and its webhook, line refunds in cash from the
/// drawer, the cap, who may refund what, a failed and an unreachable PSP, the automatic refund of a cancelled paid order.
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class RefundTests(PaymentsApp app)
{
    private const string Refunds = "/api/payments/refunds";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_full_card_refund_goes_back_through_the_PSP_and_publishes_one_RefundIssued()
    {
        var shop = await ShopAsync();
        var customer = Guid.CreateVersion7();
        var (latte, bagels) = (Line("Latte", 1, 6.00m, taxable: true), Line("Bagel", 2, 14.00m, taxable: false));
        var orderId = await app.OrderAsync(shop.StoreId, [latte, bagels], customer);
        var paymentId = await PayByCardAsync(shop, orderId);

        var refundId = Guid.CreateVersion7();
        using var refunded = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId, orderId, reason = "Wrong order" });

        Assert.True(refunded.StatusCode == HttpStatusCode.Created, await refunded.Content.ReadAsStringAsync(Ct));
        var body = await PaymentsApp.ReadAsync(refunded);
        Assert.Equal(("Pending", 20.53m, 0.53m), (body.GetProperty("status").GetString(), body.GetProperty("amount").GetDecimal(), body.GetProperty("taxRefunded").GetDecimal()));
        var refund = await RefundAsync(shop.StoreId, refundId, r => r.Status != RefundStatus.Pending);
        Assert.Equal(RefundStatus.Succeeded, refund.Status);
        Assert.Equal((shop.CashierStaff, shop.ManagerStaff, $"re_fake_{refundId:N}"), (refund.IssuedByStaffId, refund.ApprovedByStaffId, refund.PspRefundId));

        await using var scope = app.Scope(shop.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var issued = Assert.Single(await db.OutboxEventsAsync<RefundIssued>(orderId.ToString(), Ct));
        Assert.Equal((refundId, paymentId, customer, 20.53m, 0.53m, PaymentMethod.Card, shop.CashierStaff), (issued.RefundId, issued.PaymentId, issued.CustomerId, issued.Amount, issued.TaxRefunded, issued.Method, issued.IssuedByStaffId));
        Assert.Null(issued.Lines);

        // The same request again is the same refund; the audit log has the issuer and the approver.
        using var again = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId, orderId, reason = "Wrong order" });
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var audit = await db.Set<AuditLogEntry>().AsNoTracking().Where(a => a.Entity == nameof(Refund) && a.EntityId == refundId.ToString()).ToListAsync(Ct);
        Assert.Contains(audit, a => a.Action == "create" && a.ActorId == shop.CashierStaff.ToString() && a.ApprovedBy == shop.ManagerStaff.ToString());

        // Nothing is left: a second refund is refused.
        using var more = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, lines = new[] { new { lineId = bagels.LineId, quantity = 1 } }, reason = "again" });
        Assert.Equal(HttpStatusCode.Conflict, more.StatusCode);
        using var listed = await app.SendAsync(shop.Cashier, HttpMethod.Get, $"{Refunds}?orderId={orderId}");
        Assert.Equal(1, (await PaymentsApp.ReadAsync(listed)).GetArrayLength());
    }

    [Fact]
    public async Task Line_refunds_in_cash_come_out_of_the_drawer_and_never_exceed_what_was_paid()
    {
        var shop = await ShopAsync();
        await OpenDrawerAsync(shop, 50m);
        var (latte, bagels) = (Line("Latte", 1, 6.00m, taxable: true), Line("Bagel", 2, 14.00m, taxable: false));
        var orderId = await app.OrderAsync(shop.StoreId, [latte, bagels]);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/cash-payments", new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = 21m })).EnsureSuccessStatusCode(); // 20.50 after rounding

        using var first = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, lines = new[] { new { lineId = latte.LineId, quantity = 1 } }, reason = "Cold" });
        using var second = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, lines = new[] { new { lineId = bagels.LineId, quantity = 2 } }, reason = "Stale" });
        using var third = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, refundTip = true, reason = "More" });

        var a = await PaymentsApp.ReadAsync(first);
        Assert.Equal(("Succeeded", 6.53m, 0.53m), (a.GetProperty("status").GetString(), a.GetProperty("amount").GetDecimal(), a.GetProperty("taxRefunded").GetDecimal()));
        var b = await PaymentsApp.ReadAsync(second);
        Assert.Equal((13.97m, 0m), (b.GetProperty("amount").GetDecimal(), b.GetProperty("taxRefunded").GetDecimal())); // trimmed to the 20.50 taken
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);

        var drawer = await PaymentsApp.ReadAsync(await app.SendAsync(shop.Cashier, HttpMethod.Get, "/api/payments/drawer-sessions/current"));
        Assert.Equal((20.50m, 20.50m, 50.00m), (drawer.GetProperty("cashSales").GetDecimal(), drawer.GetProperty("refunds").GetDecimal(), drawer.GetProperty("expected").GetDecimal()));

        await using var scope = app.Scope(shop.StoreId);
        var issued = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().OutboxEventsAsync<RefundIssued>(orderId.ToString(), Ct);
        Assert.Equal([6.53m, 13.97m], issued.Select(e => e.Amount));
        Assert.Equal([new RefundLine(latte.LineId, 1)], issued[0].Lines!);
    }

    [Fact]
    public async Task Refunds_need_a_manager_and_large_or_cash_for_card_ones_an_owner()
    {
        var shop = await ShopAsync();
        var orderId = await app.OrderAsync(shop.StoreId, 120.00m);
        await PayByCardAsync(shop, orderId);
        var owner = shop.Cashier with { OverrideToken = (await app.Tokens.IssueAsync(Guid.CreateVersion7(), CoffeeShopRoles.Owner, shop.StoreId, shop.Cashier.ObjectId, Ct)).Token };

        using var byCashier = await app.SendAsync(shop.Cashier, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, reason = "x" });
        using var overLimit = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, reason = "x" });
        using var noReason = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId });
        using var cashForCard = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, reason = "x", method = "Cash" });
        using var byOwner = await app.SendAsync(owner, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId, reason = "Catering cancelled" });

        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, overLimit.StatusCode);
        Assert.Contains("owner", await overLimit.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, noReason.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, cashForCard.StatusCode);
        Assert.True(byOwner.StatusCode == HttpStatusCode.Created, await byOwner.Content.ReadAsStringAsync(Ct));

        // A cash payment cannot go back to a card.
        await OpenDrawerAsync(shop, 0m);
        var cashOrder = await app.OrderAsync(shop.StoreId, 5.00m);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/cash-payments", new { paymentId = Guid.CreateVersion7(), orderId = cashOrder, amountTendered = 5m })).EnsureSuccessStatusCode();
        using var cardForCash = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = Guid.CreateVersion7(), orderId = cashOrder, reason = "x", method = "Card" });
        Assert.Equal(HttpStatusCode.BadRequest, cardForCash.StatusCode);
    }

    [Fact]
    public async Task A_refund_the_bank_declines_fails_and_an_unreachable_PSP_saves_nothing()
    {
        var shop = await ShopAsync();
        var (scone, muffin) = (Line("Scone", 1, 3.13m, taxable: false), Line("Muffin", 1, 5.10m, taxable: false));
        var orderId = await app.OrderAsync(shop.StoreId, [scone, muffin]);
        await PayByCardAsync(shop, orderId);
        using var refundsFailed = app.Metric("payments.refunds_failed");

        var refundId = Guid.CreateVersion7();
        app.Psp.Unavailable = true;
        try
        {
            using var down = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId, orderId, lines = new[] { new { lineId = scone.LineId, quantity = 1 } }, reason = "Burnt" });
            Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        }
        finally
        {
            app.Psp.Unavailable = false;
        }

        await using var scope = app.Scope(shop.StoreId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        Assert.False(await db.Refunds.AnyAsync(r => r.Id == refundId, Ct));

        // The same id again once the PSP is back; the fake bank declines refunds of x.13.
        using var retried = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId, orderId, lines = new[] { new { lineId = scone.LineId, quantity = 1 } }, reason = "Burnt" });
        Assert.Equal(HttpStatusCode.Created, retried.StatusCode);
        var declined = await RefundAsync(shop.StoreId, refundId, r => r.Status != RefundStatus.Pending);
        Assert.Equal(RefundStatus.Failed, declined.Status);
        Assert.NotNull(declined.FailureMessage);
        Assert.Single(refundsFailed.GetMeasurementSnapshot());
        await db.ShouldNotHavePublishedAsync<RefundIssued>(orderId.ToString(), Ct);

        // A failed refund does not count against what is left.
        var other = Guid.CreateVersion7();
        using var muffinBack = await app.SendAsync(shop.Approved, HttpMethod.Post, Refunds, new { refundId = other, orderId, lines = new[] { new { lineId = muffin.LineId, quantity = 1 } }, reason = "Dry" });
        Assert.Equal(HttpStatusCode.Created, muffinBack.StatusCode);
        Assert.Equal(RefundStatus.Succeeded, (await RefundAsync(shop.StoreId, other, r => r.Status != RefundStatus.Pending)).Status);
    }

    [Fact]
    public async Task A_cancelled_paid_order_is_refunded_automatically_once()
    {
        var shop = await ShopAsync();
        var cardOrder = await app.OrderAsync(shop.StoreId, 7.18m); // .18: the customer adds an 18 % tip on the reader
        await PayByCardAsync(shop, cardOrder);

        await app.DeliverAsync<OrderCancelled, OrderEventHandlers>(new OrderCancelled(cardOrder, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = shop.StoreId });

        var auto = await RefundAsync(shop.StoreId, RefundService.AutomaticRefundId(cardOrder), r => r.Status != RefundStatus.Pending);
        Assert.Equal((RefundStatus.Succeeded, true, 7.18m, null), (auto.Status, auto.IsAutomatic, auto.Amount, auto.IssuedByStaffId));
        Assert.True(auto.TipRefunded > 0);
        await using (var scope = app.Scope(shop.StoreId))
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            Assert.Equal(1, await db.Refunds.CountAsync(r => r.OrderId == cardOrder, Ct));
            Assert.Single(await db.OutboxEventsAsync<RefundIssued>(cardOrder.ToString(), Ct));
        }

        // Cash: a pending refund the manager pays out from the drawer.
        await OpenDrawerAsync(shop, 20m);
        var cashOrder = await app.OrderAsync(shop.StoreId, 4.37m);
        (await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/cash-payments", new { paymentId = Guid.CreateVersion7(), orderId = cashOrder, amountTendered = 5m })).EnsureSuccessStatusCode();
        await app.DeliverAsync<OrderCancelled, OrderEventHandlers>(new OrderCancelled(cashOrder, OrderCancelReason.PaymentAfterCancel, WasPaid: true) { StoreId = shop.StoreId });

        using var pending = await app.SendAsync(shop.Cashier, HttpMethod.Get, $"{Refunds}?status=Pending");
        var listed = Assert.Single((await PaymentsApp.ReadAsync(pending)).EnumerateArray());
        Assert.Equal((cashOrder, 4.35m), (listed.GetProperty("orderId").GetGuid(), listed.GetProperty("total").GetDecimal()));
        var id = listed.GetProperty("id").GetGuid();

        using var byCashier = await app.SendAsync(shop.Cashier, HttpMethod.Post, $"{Refunds}/{id}/complete");
        using var paidOut = await app.SendAsync(shop.Approved, HttpMethod.Post, $"{Refunds}/{id}/complete");
        using var twice = await app.SendAsync(shop.Approved, HttpMethod.Post, $"{Refunds}/{id}/complete");

        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);
        Assert.Equal("Succeeded", (await PaymentsApp.ReadAsync(paidOut)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
        var drawer = await PaymentsApp.ReadAsync(await app.SendAsync(shop.Cashier, HttpMethod.Get, "/api/payments/drawer-sessions/current"));
        Assert.Equal((4.35m, 20.00m), (drawer.GetProperty("refunds").GetDecimal(), drawer.GetProperty("expected").GetDecimal()));
    }

    private sealed record Shop(Guid StoreId, TestCaller Cashier, TestCaller Approved, Guid CashierStaff, Guid ManagerStaff, Guid TerminalId);

    private async Task<Shop> ShopAsync()
    {
        var storeId = Guid.CreateVersion7();
        var cashierStaff = Guid.CreateVersion7();
        var managerStaff = Guid.CreateVersion7();
        var cashier = await TestCaller.Device(storeId).WithStaffAsync(app.Tokens, cashierStaff, CoffeeShopRoles.Cashier, Ct);
        var approved = cashier with { OverrideToken = (await app.Tokens.IssueAsync(managerStaff, CoffeeShopRoles.Manager, storeId, cashier.ObjectId, Ct)).Token };
        return new Shop(storeId, cashier, approved, cashierStaff, managerStaff, await app.TerminalAsync(storeId));
    }

    private async Task<Guid> PayByCardAsync(Shop shop, Guid orderId)
    {
        var paymentId = Guid.CreateVersion7();
        using var started = await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId = shop.TerminalId });
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        Assert.Equal(PaymentStatus.Succeeded, (await app.PaymentAsync(shop.StoreId, paymentId, p => p.Status != PaymentStatus.Processing)).Status);
        return paymentId;
    }

    private async Task OpenDrawerAsync(Shop shop, decimal openingFloat)
    {
        using var opened = await app.SendAsync(shop.Cashier, HttpMethod.Post, "/api/payments/drawer-sessions", new { id = Guid.CreateVersion7(), openingFloat });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
    }

    private async Task<Refund> RefundAsync(Guid storeId, Guid refundId, Func<Refund, bool> until)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using (var scope = app.Scope(storeId))
            {
                var refund = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Refunds.AsNoTracking().SingleAsync(r => r.Id == refundId, Ct);
                if (until(refund) || DateTime.UtcNow > deadline)
                {
                    return refund;
                }
            }

            await Task.Delay(50, Ct);
        }
    }

    private static OrderLine Line(string name, int quantity, decimal total, bool taxable) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), name, "M", quantity, total / quantity, [], total,
        taxable ? TaxCategory.PreparedFoodAndDrink : TaxCategory.PackagedGroceryFood, taxable, null, Station.Bar, null);
}

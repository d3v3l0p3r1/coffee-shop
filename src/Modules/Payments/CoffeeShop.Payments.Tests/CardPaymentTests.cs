using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Card payments end to end with the fake PSP (T23 acceptance 1, 3–7): start on a reader, the tap, the signed webhook,
/// the events; decline, timeout, tip, replayed and forged webhooks, idempotent starts, a lost webhook, an order not
/// yet known, a cancel, and no card data in the database or the logs.
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed partial class CardPaymentTests(PaymentsApp app)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tap_pays_the_order_and_publishes_PaymentSucceeded_with_the_card()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(9.80m);
        using var succeededMetric = app.Metric("payments.succeeded");

        var paymentId = Guid.CreateVersion7();
        using var started = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });

        Assert.True(started.StatusCode == HttpStatusCode.Accepted, await started.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Processing", (await PaymentsApp.ReadAsync(started)).GetProperty("status").GetString());
        var payment = await app.PaymentAsync(storeId, paymentId, p => p.Status != PaymentStatus.Processing);
        Assert.Equal(PaymentStatus.Succeeded, payment.Status);
        Assert.Equal("Card", Assert.Single(succeededMetric.GetMeasurementSnapshot()).Tags["method"]);
        Assert.Equal((9.80m, 9.80m, 0m, "visa", "4242"), (payment.AmountDue, payment.AmountCollected, payment.TipAmount, payment.CardBrand, payment.CardLast4));

        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var succeeded = await db.ShouldHavePublishedAsync<PaymentSucceeded>(orderId.ToString(), Ct);
        Assert.Equal((paymentId, 9.80m, 0m, "4242", PaymentMethod.Card), (succeeded.PaymentId, succeeded.AmountCollected, succeeded.TipAmount, succeeded.CardLast4, succeeded.Method));
        Assert.Equal(SnapshotStatus.Paid, (await db.OrderSnapshots.SingleAsync(s => s.OrderId == orderId, Ct)).Status);

        using var read = await app.SendAsync(cashier, HttpMethod.Get, $"/api/payments/payments?orderId={orderId}");
        Assert.Equal("Succeeded", (await PaymentsApp.ReadAsync(read))[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_tip_chosen_on_the_reader_is_separate_from_the_amount_collected()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(10.18m); // .18: the fake customer tips 18 %

        var paymentId = await StartAsync(cashier, orderId, terminalId);
        var payment = await app.PaymentAsync(storeId, paymentId, p => p.Status != PaymentStatus.Processing);

        Assert.Equal((PaymentStatus.Succeeded, 10.18m, 1.83m), (payment.Status, payment.AmountCollected, payment.TipAmount));
        await using var scope = app.Scope(storeId);
        var succeeded = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().ShouldHavePublishedAsync<PaymentSucceeded>(orderId.ToString(), Ct);
        Assert.Equal((10.18m, 1.83m), (succeeded.AmountDue, succeeded.TipAmount));
    }

    [Fact]
    public async Task A_declined_card_fails_the_payment_and_leaves_the_order_open_for_another_try()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(5.13m); // .13: declined
        using var failedMetric = app.Metric("payments.failed");

        var declined = await StartAsync(cashier, orderId, terminalId);
        var payment = await app.PaymentAsync(storeId, declined, p => p.Status != PaymentStatus.Processing);

        Assert.Equal((PaymentStatus.Failed, PaymentFailureReason.Declined), (payment.Status, payment.FailureReason));
        var measured = Assert.Single(failedMetric.GetMeasurementSnapshot());
        Assert.Equal((1L, "Card", "Declined"), (measured.Value, measured.Tags["method"], measured.Tags["reason"]));
        await using (var scope = app.Scope(storeId))
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            var failed = await db.ShouldHavePublishedAsync<PaymentFailed>(orderId.ToString(), Ct);
            Assert.Equal((PaymentFailureReason.Declined, true), (failed.Reason, failed.Retryable));
            Assert.Equal(SnapshotStatus.Open, (await db.OrderSnapshots.SingleAsync(s => s.OrderId == orderId, Ct)).Status);
        }

        // The cashier tries again with a new payment id: allowed, because the first attempt is over.
        using var again = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId = Guid.CreateVersion7(), orderId, terminalId });
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
    }

    [Fact]
    public async Task No_answer_from_the_reader_times_out_after_90_seconds()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(6.14m); // .14: the customer never taps

        var paymentId = await StartAsync(cashier, orderId, terminalId);
        Assert.Equal(0, await app.Monitor.RunOnceAsync(Ct)); // not 90 s yet
        app.Clock.Advance(TimeSpan.FromSeconds(91));
        await app.Monitor.RunOnceAsync(Ct);

        var payment = await app.PaymentAsync(storeId, paymentId);
        Assert.Equal((PaymentStatus.Failed, PaymentFailureReason.Timeout), (payment.Status, payment.FailureReason));
        await using var scope = app.Scope(storeId);
        var failed = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().ShouldHavePublishedAsync<PaymentFailed>(orderId.ToString(), Ct);
        Assert.Equal(PaymentFailureReason.Timeout, failed.Reason);
    }

    [Fact]
    public async Task A_lost_webhook_is_settled_by_the_reconciliation_job()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(7.14m);
        var paymentId = await StartAsync(cashier, orderId, terminalId);
        var reference = (await app.PaymentAsync(storeId, paymentId)).PspReference!;

        // The customer paid, but the webhook never arrived.
        Assert.True(app.Psp.TrySettleSilently(reference, PspStatus.Succeeded));
        app.Clock.Advance(TimeSpan.FromSeconds(91));
        await app.Monitor.RunOnceAsync(Ct);

        var payment = await app.PaymentAsync(storeId, paymentId);
        Assert.Equal((PaymentStatus.Succeeded, 7.14m), (payment.Status, payment.AmountCollected));
        await using var scope = app.Scope(storeId);
        await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().ShouldHavePublishedAsync<PaymentSucceeded>(orderId.ToString(), Ct);
    }

    [Fact]
    public async Task A_replayed_webhook_changes_the_payment_once_and_a_forged_one_is_refused()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(8.14m);
        var paymentId = await StartAsync(cashier, orderId, terminalId);
        var reference = (await app.PaymentAsync(storeId, paymentId)).PspReference!;
        Assert.True(app.Psp.TrySettleSilently(reference, PspStatus.Succeeded));
        var (body, signature) = app.Psp.CreateWebhook("evt_replayed", "payment_intent.succeeded", reference);

        for (var i = 0; i < 3; i++)
        {
            using var response = await PostWebhookAsync(body, signature);
            Assert.True(response.StatusCode == HttpStatusCode.OK, string.Join("\n", app.Logs.Where(l => l.StartsWith("Error", StringComparison.Ordinal) || l.StartsWith("Critical", StringComparison.Ordinal)).TakeLast(3)));
        }

        await using (var scope = app.Scope(storeId))
        {
            var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
            Assert.Single(await db.OutboxEventsAsync<PaymentSucceeded>(orderId.ToString(), Ct));
            Assert.Equal(1, await db.PspWebhookEvents.CountAsync(e => e.EventId == "evt_replayed", Ct));
        }

        using var forged = await PostWebhookAsync(body.Replace("evt_replayed", "evt_forged", StringComparison.Ordinal), signature);
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        Assert.Contains(app.Logs, l => l.Contains("Rejected a fake webhook", StringComparison.Ordinal));
        using var unsigned = await PostWebhookAsync(body, signature: null);
        Assert.Equal(HttpStatusCode.BadRequest, unsigned.StatusCode);
        using var other = await PostWebhookAsync(body, signature, provider: "stripe");
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Starting_twice_with_the_same_payment_id_makes_one_payment_at_the_PSP()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(4.14m);
        var paymentId = Guid.CreateVersion7();

        using var first = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });
        using var second = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });

        Assert.Equal((HttpStatusCode.Accepted, HttpStatusCode.Accepted), (first.StatusCode, second.StatusCode));
        var reader = (await app.PaymentAsync(storeId, paymentId)).PspReaderId!;
        Assert.Single(app.Psp.StartedOn(reader));

        // Another payment id for the same order while the first is on the reader: refused.
        using var other = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId = Guid.CreateVersion7(), orderId, terminalId });
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
    }

    [Fact]
    public async Task An_order_not_yet_known_answers_409_with_Retry_After_and_the_retry_succeeds()
    {
        var storeId = Guid.CreateVersion7();
        var cashier = await app.CashierAsync(storeId);
        var terminalId = await app.TerminalAsync(storeId);
        var orderId = Guid.CreateVersion7();
        var paymentId = Guid.CreateVersion7();

        using var early = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });
        Assert.Equal(HttpStatusCode.Conflict, early.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(1), early.Headers.RetryAfter?.Delta);
        Assert.Equal(CardPaymentEndpoints.OrderNotReady, (await PaymentsApp.ReadAsync(early)).GetProperty("type").GetString());

        await app.DeliverAsync<OrderCreated, OrderEventHandlers>(await CreatedAsync(storeId, orderId, 3.50m));
        using var retry = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(PaymentStatus.Succeeded, (await app.PaymentAsync(storeId, paymentId, p => p.Status == PaymentStatus.Succeeded)).Status);
    }

    [Fact]
    public async Task The_cashier_can_cancel_and_a_cancelled_order_stops_the_reader()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(3.14m);
        var paymentId = await StartAsync(cashier, orderId, terminalId);

        using var cancel = await app.SendAsync(cashier, HttpMethod.Post, $"/api/payments/terminal-payments/{paymentId}/cancel");
        Assert.Equal(HttpStatusCode.OK, cancel.StatusCode);
        var payment = await app.PaymentAsync(storeId, paymentId);
        Assert.Equal((PaymentStatus.Cancelled, PaymentFailureReason.CancelledAtTerminal), (payment.Status, payment.FailureReason));

        // Second attempt, then Ordering cancels the order: the reader is stopped, the snapshot closed.
        var second = await StartAsync(cashier, orderId, terminalId);
        await app.DeliverAsync<OrderCancelled, OrderEventHandlers>(new OrderCancelled(orderId, OrderCancelReason.CancelledByStaff, WasPaid: false) { StoreId = storeId });
        Assert.Equal(PaymentStatus.Cancelled, (await app.PaymentAsync(storeId, second)).Status);
        await using var scope = app.Scope(storeId);
        Assert.Equal(SnapshotStatus.Cancelled, (await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().OrderSnapshots.SingleAsync(s => s.OrderId == orderId, Ct)).Status);
        using var late = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId = Guid.CreateVersion7(), orderId, terminalId });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
    }

    [Fact]
    public async Task No_card_data_beyond_brand_and_last_4_is_stored_or_logged()
    {
        var (storeId, cashier, orderId, terminalId) = await ReadyAsync(2.50m);
        var paymentId = await StartAsync(cashier, orderId, terminalId);
        await app.PaymentAsync(storeId, paymentId, p => p.Status == PaymentStatus.Succeeded);

        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var payloads = await db.PspWebhookEvents.Select(e => e.Payload).ToListAsync(Ct);
        Assert.NotEmpty(payloads);
        Assert.All(payloads, p => Assert.DoesNotMatch(CardLike(), p));
        Assert.All(payloads, p => Assert.DoesNotContain("exp_", p, StringComparison.Ordinal));
        // Migration ids (14 digits) appear in the migration logs and SQL: not card numbers.
        var logs = app.Logs.Where(l => !l.Contains("Migrations", StringComparison.Ordinal) && !l.Contains("__ef_migrations_history", StringComparison.Ordinal)).ToList();
        Assert.All(logs, l => Assert.DoesNotMatch(CardLike(), l));
    }

    [Fact]
    public async Task Cashiers_list_readers_and_only_managers_register_them()
    {
        var storeId = Guid.CreateVersion7();
        var device = TestCaller.Device(storeId);
        var cashier = await device.WithStaffAsync(app.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        await app.TerminalAsync(storeId);
        var mine = await app.TerminalAsync(storeId, pairedDeviceId: device.ObjectId);

        using var list = await app.SendAsync(cashier, HttpMethod.Get, "/api/payments/terminals");
        var readers = await PaymentsApp.ReadAsync(list);
        Assert.Equal(2, readers.GetArrayLength());
        Assert.Equal([mine], readers.EnumerateArray().Where(r => r.GetProperty("isPairedWithMe").GetBoolean()).Select(r => r.GetProperty("id").GetGuid()));

        using var refused = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminals", new { pspReaderId = "tmr_x", label = "X" });
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using var otherStore = await app.SendAsync(await app.CashierAsync(Guid.CreateVersion7()), HttpMethod.Get, "/api/payments/terminals");
        Assert.Equal(0, (await PaymentsApp.ReadAsync(otherStore)).GetArrayLength());
    }

    // 13–19 digits in a row: a card number. Digit runs inside hex ids (event ids, GUIDs in N format) are not.
    [GeneratedRegex(@"(?<![\da-fA-F])\d{13,19}(?![\da-fA-F])")]
    private static partial Regex CardLike();

    private async Task<(Guid StoreId, TestCaller Cashier, Guid OrderId, Guid TerminalId)> ReadyAsync(decimal total)
    {
        var storeId = Guid.CreateVersion7();
        return (storeId, await app.CashierAsync(storeId), await app.OrderAsync(storeId, total), await app.TerminalAsync(storeId));
    }

    private async Task<Guid> StartAsync(TestCaller cashier, Guid orderId, Guid terminalId)
    {
        var paymentId = Guid.CreateVersion7();
        using var response = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId });
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        return paymentId;
    }

    private Task<OrderCreated> CreatedAsync(Guid storeId, Guid orderId, decimal total) =>
        Task.FromResult(new OrderCreated(
            orderId, 9, OrderChannel.Counter, ConsumptionMode.DineIn, null, [], total, 0, total, 0, 0.08875m, 0, total, "USD", null, null)
        { StoreId = storeId, OccurredAt = app.Clock.GetUtcNow() });

    private async Task<HttpResponseMessage> PostWebhookAsync(string body, string? signature, string provider = "fake")
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/webhooks/psp/{provider}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        if (signature is not null)
        {
            request.Headers.Add(FakePaymentProvider.SignatureHeader, signature);
        }

        return await app.Client.SendAsync(request, Ct);
    }
}

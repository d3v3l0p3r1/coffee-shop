using System.Net;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Orders;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.Time.Testing;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

/// <summary>
/// Card payments from the POS (T23): the register's reader, a new payment id per attempt, the retry while Payments has
/// not seen the order yet, a decline that keeps the cart for another try, and the cashier's cancel. Cash (T24): the
/// rounded cash due, change and tip, opening the drawer from the tender screen, too little cash, paper slips.
/// </summary>
public sealed class CheckoutTests
{
    private static readonly Guid Reader = Guid.CreateVersion7();
    private static readonly Guid OtherReader = Guid.CreateVersion7();
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public async Task A_card_payment_runs_on_this_registers_reader_and_shows_the_tip()
    {
        var (checkout, cart, http, state) = await ReadyAsync();
        state.PaymentStatus = PaymentStatus.Succeeded;
        state.OrderStatus = OrderStatus.Paid;

        await checkout.PayAsync(cart, PaymentMethod.Card, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        Assert.Equal((1.80m, "4242"), (checkout.Payment!.TipAmount, checkout.Payment.CardLast4));
        var start = Assert.Single(http.Calls, c => c.Path == "/api/payments/terminal-payments");
        Assert.Contains(Reader.ToString(), start.Body, StringComparison.Ordinal); // the paired reader, not the other one
    }

    [Fact]
    public async Task The_start_is_retried_while_Payments_has_not_seen_the_order()
    {
        var (checkout, cart, http, state) = await ReadyAsync();
        state.NotReadyAnswers = 2;
        state.OrderStatus = OrderStatus.Paid;

        await checkout.PayAsync(cart, PaymentMethod.Card, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        var starts = http.Calls.Where(c => c.Path == "/api/payments/terminal-payments").Select(c => c.Body).ToList();
        Assert.Equal(3, starts.Count);
        Assert.Single(starts.Distinct()); // the same payment id each time
    }

    [Fact]
    public async Task A_declined_card_keeps_the_cart_and_the_next_try_is_a_new_payment_of_the_same_order()
    {
        var (checkout, cart, http, state) = await ReadyAsync();
        state.PaymentStatus = PaymentStatus.Failed;
        state.FailureReason = PaymentFailureReason.Declined;

        await checkout.PayAsync(cart, PaymentMethod.Card, Ct);

        Assert.Equal(CheckoutStep.Failed, checkout.Step);
        Assert.Equal("The card was declined. Try another card or take cash.", checkout.Error);
        Assert.NotEmpty(cart.Lines);

        checkout.Reset();
        state.PaymentStatus = PaymentStatus.Succeeded;
        state.OrderStatus = OrderStatus.Paid;
        await checkout.PayAsync(cart, PaymentMethod.Card, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        var creates = http.Calls.Where(c => c.Path == "/api/ordering/orders" && c.Method == HttpMethod.Post).Select(c => c.Body).ToList();
        Assert.Single(creates.Distinct()); // same order id
        Assert.Equal(2, http.Calls.Where(c => c.Path == "/api/payments/terminal-payments").Select(c => c.Body).Distinct().Count());
    }

    [Fact]
    public async Task Without_a_reader_for_this_register_card_is_refused_with_a_hint()
    {
        var (checkout, cart, _, state) = await ReadyAsync();
        state.Terminals = [new CardTerminal(Reader, "A", null, true, false), new CardTerminal(OtherReader, "B", null, true, false)];

        await checkout.PayAsync(cart, PaymentMethod.Card, Ct);

        Assert.Equal(CheckoutStep.Failed, checkout.Step);
        Assert.Contains("No card reader", checkout.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_cashier_cancels_a_card_payment_on_the_reader()
    {
        var (checkout, cart, http, state) = await ReadyAsync();
        state.PaymentStatus = PaymentStatus.Processing;
        var paying = checkout.PayAsync(cart, PaymentMethod.Card, Ct);
        for (var i = 0; i < 100 && checkout.Step != CheckoutStep.AwaitingPayment; i++)
        {
            await Task.Delay(10, Ct);
        }

        state.PaymentStatus = PaymentStatus.Cancelled;
        state.FailureReason = PaymentFailureReason.CancelledAtTerminal;
        await checkout.CancelCardAsync(Ct);
        await paying;

        Assert.Contains(http.Calls, c => c.Path.EndsWith("/cancel", StringComparison.Ordinal));
        Assert.Equal(CheckoutStep.Failed, checkout.Step);
        Assert.Equal("The card payment was cancelled. Try again or take cash.", checkout.Error);
    }

    [Fact]
    public async Task Cash_is_rounded_down_to_the_nickel_and_the_change_is_shown()
    {
        var (checkout, cart, http, state) = await ReadyAsync(total: 9.83m);

        await checkout.PayAsync(cart, PaymentMethod.Cash, Ct);

        Assert.Equal(CheckoutStep.CashTender, checkout.Step);
        Assert.Equal((9.80m, 0.03m), (checkout.CashDue, checkout.CashRoundingAdjustment));
        await checkout.CompleteCashAsync(cart, 20m, 0.20m, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        Assert.Equal((10.00m, 0.20m, 0.03m), (checkout.Payment!.ChangeGiven, checkout.Payment.TipAmount, checkout.Payment.RoundingAdjustment));
        var body = Assert.Single(http.Calls, c => c.Path == "/api/payments/cash-payments").Body!;
        Assert.Contains("\"amountTendered\":20", body, StringComparison.Ordinal);
        Assert.Contains("\"tipAmount\":0.2", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_an_open_drawer_the_cashier_opens_it_on_the_tender_screen()
    {
        var (checkout, cart, http, state) = await ReadyAsync();
        state.DrawerOpen = false;

        await checkout.PayAsync(cart, PaymentMethod.Cash, Ct);
        Assert.Null(checkout.Drawer);
        await checkout.OpenDrawerAsync(150m, Ct);
        Assert.NotNull(checkout.Drawer);
        await checkout.CompleteCashAsync(cart, 9.80m, 0, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        Assert.Contains("\"openingFloat\":150", Assert.Single(http.Calls, c => c.Path == "/api/payments/drawer-sessions" && c.Method == HttpMethod.Post).Body!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Too_little_cash_or_an_overtip_stays_on_the_tender_screen_without_a_call()
    {
        var (checkout, cart, http, _) = await ReadyAsync();
        await checkout.PayAsync(cart, PaymentMethod.Cash, Ct);

        await checkout.CompleteCashAsync(cart, 9.75m, 0, Ct);
        Assert.Equal((CheckoutStep.CashTender, "Less than the cash due."), (checkout.Step, checkout.CashError));
        await checkout.CompleteCashAsync(cart, 10m, 0.25m, Ct);
        Assert.Equal((CheckoutStep.CashTender, "The tip is more than the change."), (checkout.Step, checkout.CashError));
        Assert.DoesNotContain(http.Calls, c => c.Path == "/api/payments/cash-payments");
    }

    [Fact]
    public async Task A_closed_drawer_answer_brings_back_the_open_drawer_step()
    {
        var (checkout, cart, _, state) = await ReadyAsync();
        await checkout.PayAsync(cart, PaymentMethod.Cash, Ct);
        state.DrawerOpen = false; // a manager closed it meanwhile

        await checkout.CompleteCashAsync(cart, 10m, 0, Ct);

        Assert.Equal(CheckoutStep.CashTender, checkout.Step);
        Assert.Null(checkout.Drawer);
        Assert.NotNull(checkout.CashError);
    }

    [Fact]
    public async Task A_paper_slip_sends_its_original_time_with_the_order_and_the_cash()
    {
        var (checkout, cart, http, _) = await ReadyAsync();
        var soldAt = new DateTimeOffset(2026, 12, 8, 14, 5, 0, TimeSpan.Zero);
        cart.SetRecordedAt(soldAt);
        for (var i = 0; i < 20 && cart.QuoteState == QuoteState.Pending; i++)
        {
            _clock.Advance(Cart.QuoteDelay);
            await Task.Delay(10, Ct);
        }

        await cart.QuoteTask;
        await checkout.PayAsync(cart, PaymentMethod.Cash, Ct);
        await checkout.CompleteCashAsync(cart, 10m, 0, Ct);

        Assert.Equal(CheckoutStep.Paid, checkout.Step);
        Assert.Contains("2026-12-08T14:05:00", Assert.Single(http.Calls, c => c.Path == "/api/ordering/orders" && c.Method == HttpMethod.Post).Body!, StringComparison.Ordinal);
        Assert.Contains("2026-12-08T14:05:00", Assert.Single(http.Calls, c => c.Path == "/api/payments/cash-payments").Body!, StringComparison.Ordinal);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(Checkout Checkout, Cart Cart, StubHandler Http, ServerState State)> ReadyAsync(decimal total = 9.80m)
    {
        var (api, http, _) = Api(_clock);
        var state = new ServerState { Total = total };
        http.Respond = state.Answer;
        var cart = new Cart(api, _clock);
        cart.SetMode(ConsumptionMode.ToGo);
        cart.Add(new CartLine(Guid.CreateVersion7(), Latte.Id, "Latte", "M", "Medium", 1, [], null));
        for (var i = 0; i < 20 && cart.QuoteState == QuoteState.Pending; i++)
        {
            _clock.Advance(Cart.QuoteDelay);
            await Task.Delay(10, Ct);
        }

        await cart.QuoteTask;
        var hub = new OrdersHubClient(new ClientOptions { ApiBaseUrl = new Uri("http://api.test/") }, new NoDevice());
        return (new Checkout(api, hub, TimeProvider.System, new PosState(api)), cart, http, state);
    }

    /// <summary>What the API answers: order, reader list, payment.</summary>
    private sealed class ServerState
    {
        public IReadOnlyList<CardTerminal> Terminals { get; set; } =
            [new CardTerminal(OtherReader, "Drive-through", null, true, false), new CardTerminal(Reader, "Counter", Guid.CreateVersion7(), true, true)];

        public int NotReadyAnswers { get; set; }

        public OrderStatus OrderStatus { get; set; } = OrderStatus.Pending;

        public PaymentStatus PaymentStatus { get; set; } = PaymentStatus.Processing;

        public PaymentFailureReason? FailureReason { get; set; }

        public decimal Total { get; set; } = 9.80m;

        public bool DrawerOpen { get; set; } = true;

        private Guid _orderId;
        private Guid _paymentId;

        public HttpResponseMessage Answer(HttpRequestMessage request)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/api/ordering/orders/quote")
            {
                return StubHandler.Json(Quote(Total - 0.80m, 0.80m));
            }

            if (path == "/api/ordering/orders" && request.Method == HttpMethod.Post)
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                _orderId = Guid.Parse(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("orderId").GetString()!);
                return StubHandler.Json(Order(OrderStatus.Pending), HttpStatusCode.Created);
            }

            if (path.StartsWith("/api/ordering/orders/", StringComparison.Ordinal))
            {
                return StubHandler.Json(Order(OrderStatus));
            }

            if (path == "/api/payments/terminals")
            {
                return StubHandler.Json(Terminals);
            }

            if (path == "/api/payments/terminal-payments")
            {
                var body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
                _paymentId = Guid.Parse(System.Text.Json.JsonDocument.Parse(body).RootElement.GetProperty("paymentId").GetString()!);
                if (NotReadyAnswers-- > 0)
                {
                    var problem = new HttpResponseMessage(HttpStatusCode.Conflict)
                    {
                        Content = new StringContent($$"""{ "type": "{{CoffeeShopApi.OrderNotReady}}", "detail": "not yet" }""", System.Text.Encoding.UTF8, "application/problem+json"),
                    };
                    problem.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                    return problem;
                }

                return StubHandler.Json(Payment(PaymentStatus.Processing), HttpStatusCode.Accepted);
            }

            if (path == "/api/payments/drawer-sessions/current")
            {
                return DrawerOpen ? StubHandler.Json(Drawer()) : new HttpResponseMessage(HttpStatusCode.NotFound);
            }

            if (path == "/api/payments/drawer-sessions" && request.Method == HttpMethod.Post)
            {
                DrawerOpen = true;
                return StubHandler.Json(Drawer(), HttpStatusCode.Created);
            }

            if (path == "/api/payments/cash-payments")
            {
                if (!DrawerOpen)
                {
                    return new HttpResponseMessage(HttpStatusCode.Conflict)
                    {
                        Content = new StringContent($$"""{ "type": "{{CoffeeShopApi.DrawerClosed}}", "detail": "Open the cash drawer on this register first." }""", System.Text.Encoding.UTF8, "application/problem+json"),
                    };
                }

                var body = System.Text.Json.JsonDocument.Parse(request.Content!.ReadAsStringAsync().GetAwaiter().GetResult()).RootElement;
                var tendered = body.GetProperty("amountTendered").GetDecimal();
                var tip = body.GetProperty("tipAmount").GetDecimal();
                var (due, adjustment) = Checkout.CashRounding(Total, 0.05m);
                OrderStatus = OrderStatus.Paid;
                return StubHandler.Json(
                    new PaymentInfo(Guid.CreateVersion7(), _orderId, PaymentMethod.Cash, PaymentStatus.Succeeded, Total, due, tip, "USD", null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
                        adjustment, tendered, tendered - due - tip),
                    HttpStatusCode.Created);
            }

            if (path.StartsWith("/api/payments/", StringComparison.Ordinal))
            {
                return StubHandler.Json(Payment(PaymentStatus));
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private OrderResponse Order(OrderStatus status) =>
            new(_orderId, 12, new DateOnly(2026, 12, 9), ConsumptionMode.ToGo, status, null, [], Total - 0.80m, 0m, 0.80m, Total, "USD", 0m, DateTimeOffset.UtcNow, null, null, null);

        private static DrawerSession Drawer() =>
            new(Guid.CreateVersion7(), Guid.CreateVersion7(), DateTimeOffset.UtcNow, null, 100m, 0m, 0m, 0m, 100m, null, null, null, null, null);

        private PaymentInfo Payment(PaymentStatus status) =>
            new(_paymentId, _orderId, PaymentMethod.Card, status, 9.80m, status == PaymentStatus.Succeeded ? 9.80m : 0m, status == PaymentStatus.Succeeded ? 1.80m : 0m,
                "USD", status == PaymentStatus.Succeeded ? "visa" : null, status == PaymentStatus.Succeeded ? "4242" : null, FailureReason, DateTimeOffset.UtcNow, null);
    }

    private sealed class NoDevice : IDeviceTokenProvider
    {
        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }
}

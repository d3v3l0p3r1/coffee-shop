using System.Globalization;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Orders;

public enum CheckoutStep
{
    Idle,
    Creating,

    /// <summary>Cash: the cashier enters the amount tendered (and opens the drawer if needed).</summary>
    CashTender,
    AwaitingPayment,
    Paid,
    Failed,
}

/// <summary>
/// Pay: creates the order from the cart (POS-generated id, so a retry is safe), starts the payment and waits until
/// Ordering says <c>Paid</c>: pushed by <c>/hubs/orders</c>, with a poll every 2 s as fallback. Card (T23): a new
/// payment id per attempt on this register's reader; the customer tips and pays on the reader; a decline, timeout or
/// cancel keeps the cart and the order, so the cashier can try again or take cash. Cash (T24): the cash due is the total
/// rounded down to the store's nickel, the cashier enters the amount tendered, the change (or part of it as a tip) is
/// recorded in this register's drawer; a paper-slip sale is cash at its original time.
/// </summary>
public sealed class Checkout(CoffeeShopApi api, OrdersHubClient hub, TimeProvider clock, PosState pos)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Longer than Payments' 90 s reader timeout, so the server's answer arrives first.</summary>
    public static readonly TimeSpan PaymentTimeout = TimeSpan.FromSeconds(120);

    /// <summary>How long to retry a start while Payments has not seen the order yet (409 order-not-ready).</summary>
    public static readonly TimeSpan OrderNotReadyWait = TimeSpan.FromSeconds(15);

    private CardTerminal? _terminal;
    private bool _paperSlip;

    public event Action? Changed;

    public CheckoutStep Step { get; private set; }

    public OrderResponse? Order { get; private set; }

    public string? Error { get; private set; }

    public PaymentMethod? Method { get; private set; }

    /// <summary>The card payment of the current attempt (status, tip, brand and last 4 once paid).</summary>
    public PaymentInfo? Payment { get; private set; }

    /// <summary>The reader the card payment runs on.</summary>
    public CardTerminal? Terminal => _terminal;

    /// <summary>Cash: this register's open drawer (null: it must be opened first).</summary>
    public DrawerSession? Drawer { get; private set; }

    /// <summary>Cash: an error on the tender screen (too little cash, the drawer closed meanwhile); the cashier fixes it there.</summary>
    public string? CashError { get; private set; }

    /// <summary>Cash: the order total rounded down to the store's increment (never up).</summary>
    public decimal CashDue => CashRounding(Order?.Total ?? 0, CashIncrement).Due;

    /// <summary>Cash: total − cash due (0.00–0.04 with a nickel increment).</summary>
    public decimal CashRoundingAdjustment => CashRounding(Order?.Total ?? 0, CashIncrement).Adjustment;

    /// <summary>Bills above this may be refused (store setting).</summary>
    public decimal CashMaxBill => pos.Bootstrap?.Store?.CashMaxBill ?? 100.00m;

    private decimal CashIncrement => pos.Bootstrap?.Store?.CashRoundingIncrement ?? 0.05m;

    /// <summary>The same rule as Payments: round down to the increment.</summary>
    public static (decimal Due, decimal Adjustment) CashRounding(decimal total, decimal increment)
    {
        if (increment <= 0)
        {
            increment = 0.01m;
        }

        var due = decimal.Round(Math.Floor(total / increment) * increment, 2);
        return (due, total - due);
    }

    public async Task PayAsync(Cart cart, PaymentMethod method, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        if (!cart.CanPay || Step is CheckoutStep.Creating or CheckoutStep.CashTender or CheckoutStep.AwaitingPayment)
        {
            return;
        }

        Method = method;
        Set(CheckoutStep.Creating);
        try
        {
            Order = await api.CreateOrderAsync(cart.ToRequest(), ct);
            if (Order.Total != cart.Quote?.Total)
            {
                // The server's price is the price; it changed since the quote (a menu update). Drop that order and let the
                // cashier see the new total before paying.
                await TryCancelAsync(Order.Id, ct);
                cart.RenewOrderId();
                Fail($"The total changed to {Order.Total.ToString("0.00", CultureInfo.InvariantCulture)}. Check the order and pay again.");
                return;
            }

            if (method == PaymentMethod.Card)
            {
                if (!await StartCardAsync(Order.Id, ct))
                {
                    return;
                }
            }
            else
            {
                _paperSlip = cart.IsPaperSlip;
                CashError = null;
                Drawer = await api.GetCurrentDrawerAsync(ct);
                Set(CheckoutStep.CashTender);
                return; // the cashier enters the cash: CompleteCashAsync
            }

            await FinishAsync(cart, ct);
        }
        catch (ApiException ex)
        {
            if (ex.UnavailableItems.Count > 0)
            {
                cart.RemoveUnavailable(ex.UnavailableItems);
            }

            Fail(ex.Message);
        }
        catch (HttpRequestException)
        {
            Fail("No connection to the server. Try again.");
        }
    }

    /// <summary>Opens this register's drawer with the counted float.</summary>
    public async Task OpenDrawerAsync(decimal openingFloat, CancellationToken ct = default)
    {
        try
        {
            CashError = null;
            Drawer = await api.OpenDrawerAsync(new OpenDrawerRequest(Guid.CreateVersion7(), openingFloat), ct);
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Conflict)
        {
            Drawer = await api.GetCurrentDrawerAsync(ct); // opened on this register meanwhile
        }
        catch (ApiException ex)
        {
            CashError = ex.Message;
        }
        catch (HttpRequestException)
        {
            CashError = "No connection to the server. Try again.";
        }

        Changed?.Invoke();
    }

    /// <summary>
    /// The customer handed over <paramref name="tendered"/>; <paramref name="tip"/> of the change is kept as a tip. Retried
    /// while Payments has not seen the order yet; then waits for Paid (Completed for a paper slip).
    /// </summary>
    public async Task CompleteCashAsync(Cart cart, decimal tendered, decimal tip, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        if (Step != CheckoutStep.CashTender || Order is null)
        {
            return;
        }

        if (tendered < CashDue || tip < 0 || tip > tendered - CashDue)
        {
            CashError = tendered < CashDue ? "Less than the cash due." : "The tip is more than the change.";
            Changed?.Invoke();
            return;
        }

        CashError = null;
        Set(CheckoutStep.AwaitingPayment);
        var request = new CashPaymentRequest(Guid.CreateVersion7(), Order.Id, tendered, tip, _paperSlip ? cart.RecordedAt : null);
        var deadline = clock.GetUtcNow() + OrderNotReadyWait;
        try
        {
            while (true)
            {
                try
                {
                    Payment = await api.PayCashAsync(request, ct);
                    break;
                }
                catch (ApiException ex) when (ex.ProblemType == CoffeeShopApi.OrderNotReady && clock.GetUtcNow() < deadline)
                {
                    await Task.Delay(ex.RetryAfter ?? TimeSpan.FromSeconds(1), clock, ct);
                }
            }

            await FinishAsync(cart, ct);
        }
        catch (ApiException ex) when (ex.ProblemType == CoffeeShopApi.DrawerClosed || ex.Status == System.Net.HttpStatusCode.BadRequest)
        {
            // Back to the tender screen: open the drawer or fix the amount.
            Drawer = ex.ProblemType == CoffeeShopApi.DrawerClosed ? null : Drawer;
            CashError = ex.Message;
            Set(CheckoutStep.CashTender);
        }
        catch (ApiException ex)
        {
            Fail(ex.Message);
        }
        catch (HttpRequestException)
        {
            // The payment may have gone through: the same payment id on the next try answers it once.
            CashError = "No connection to the server. Try again.";
            Set(CheckoutStep.CashTender);
        }
    }

    private async Task FinishAsync(Cart cart, CancellationToken ct)
    {
        Order = await WaitForPaidAsync(Order!.Id, ct);
        if (Payment is { Status: PaymentStatus.Failed or PaymentStatus.Cancelled } failed)
        {
            Fail(FailureText(failed.FailureReason));
        }
        else if (Order.Status is OrderStatus.Paid or OrderStatus.InProgress or OrderStatus.Completed)
        {
            if (Payment is { Method: PaymentMethod.Card } card)
            {
                Payment = await api.GetPaymentAsync(card.Id, ct); // the tip and card shown on the paid screen
            }

            Set(CheckoutStep.Paid);
        }
        else if (Order.Status == OrderStatus.Cancelled)
        {
            cart.RenewOrderId();
            Fail("The order was cancelled. Pay again to send it as a new order.");
        }
        else
        {
            Fail("The payment did not complete yet. Try again; the same order is used.");
        }
    }

    /// <summary>Back to a new order after the receipt choice, or back to the cart after a failure.</summary>
    public void Reset()
    {
        Order = null;
        Error = null;
        CashError = null;
        Method = null;
        Payment = null;
        Set(CheckoutStep.Idle);
    }

    /// <summary>The cashier stops the card payment on the reader (the customer changed their mind, wants to pay cash).</summary>
    public async Task CancelCardAsync(CancellationToken ct = default)
    {
        if (Step != CheckoutStep.AwaitingPayment || Payment is not { } payment)
        {
            return;
        }

        try
        {
            Payment = await api.CancelCardPaymentAsync(payment.Id, ct);
        }
        catch (ApiException ex) when (ex.Status == System.Net.HttpStatusCode.Conflict)
        {
            // the customer paid in the same second: the wait sees Paid
        }
        catch (HttpRequestException)
        {
            // the reader times out on its own after 90 s
        }
    }

    // A new payment id per attempt; retried while Payments has not seen the order yet (it arrives over Kafka).
    private async Task<bool> StartCardAsync(Guid orderId, CancellationToken ct)
    {
        _terminal ??= await PickTerminalAsync(ct);
        if (_terminal is null)
        {
            Fail("No card reader is set up for this register. Ask a manager to pair one, or take cash.");
            return false;
        }

        var request = new StartCardPaymentRequest(Guid.CreateVersion7(), orderId, _terminal.Id);
        var deadline = clock.GetUtcNow() + OrderNotReadyWait;
        while (true)
        {
            try
            {
                Payment = await api.StartCardPaymentAsync(request, ct);
                break;
            }
            catch (ApiException ex) when (ex.ProblemType == CoffeeShopApi.OrderNotReady && clock.GetUtcNow() < deadline)
            {
                await Task.Delay(ex.RetryAfter ?? TimeSpan.FromSeconds(1), clock, ct);
            }
        }

        if (Payment.Status is PaymentStatus.Failed or PaymentStatus.Cancelled)
        {
            Fail(FailureText(Payment.FailureReason));
            return false;
        }

        Set(CheckoutStep.AwaitingPayment);
        return true;
    }

    private async Task<CardTerminal?> PickTerminalAsync(CancellationToken ct)
    {
        var terminals = await api.GetTerminalsAsync(ct);
        return terminals.FirstOrDefault(t => t.IsPairedWithMe) ?? (terminals.Count == 1 ? terminals[0] : null);
    }

    public static string FailureText(PaymentFailureReason? reason) => reason switch
    {
        PaymentFailureReason.Declined => "The card was declined. Try another card or take cash.",
        PaymentFailureReason.Timeout => "No card was presented in time. Try again or take cash.",
        PaymentFailureReason.CancelledAtTerminal => "The card payment was cancelled. Try again or take cash.",
        _ => "The card reader had a problem. Try again or take cash.",
    };

    private async Task<OrderResponse> WaitForPaidAsync(Guid orderId, CancellationToken ct)
    {
        var settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnStatus(OrderStatusChanged message)
        {
            if (message.OrderId == orderId && message.Status != OrderStatus.Pending)
            {
                settled.TrySetResult();
            }
        }

        hub.StatusChanged += OnStatus;
        try
        {
            var deadline = clock.GetUtcNow() + PaymentTimeout;
            while (true)
            {
                var order = await api.GetOrderAsync(orderId, ct);
                if (order.Status != OrderStatus.Pending || clock.GetUtcNow() >= deadline)
                {
                    return order;
                }

                // A card payment can end without the order changing: declined, timed out, cancelled.
                if (Payment is { } payment && Method == PaymentMethod.Card)
                {
                    Payment = await api.GetPaymentAsync(payment.Id, ct);
                    if (Payment.Status is PaymentStatus.Failed or PaymentStatus.Cancelled)
                    {
                        return order;
                    }
                }

                // Wake on the hub message, or poll again after 2 s if the push is lost.
                await Task.WhenAny(settled.Task, Task.Delay(PollInterval, clock, ct));
                ct.ThrowIfCancellationRequested();
            }
        }
        finally
        {
            hub.StatusChanged -= OnStatus;
        }
    }

    private async Task TryCancelAsync(Guid orderId, CancellationToken ct)
    {
        try
        {
            await api.CancelOrderAsync(orderId, ct: ct);
        }
        catch (ApiException)
        {
            // unpaid orders are cancelled by Ordering's sweeper after the payment timeout anyway
        }
    }

    private void Fail(string message)
    {
        Error = message;
        Set(CheckoutStep.Failed);
    }

    private void Set(CheckoutStep step)
    {
        Step = step;
        Changed?.Invoke();
    }
}

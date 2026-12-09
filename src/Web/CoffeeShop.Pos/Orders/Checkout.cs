using System.Globalization;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Orders;

public enum CheckoutStep
{
    Idle,
    Creating,
    AwaitingPayment,
    Paid,
    Failed,
}

/// <summary>
/// Pay: creates the order from the cart (POS-generated id, so a retry is safe), starts the payment and waits until
/// Ordering says <c>Paid</c>: pushed by <c>/hubs/orders</c>, with a poll every 2 s as fallback. Card (T23): a new
/// payment id per attempt on this register's reader; the customer tips and pays on the reader; a decline, timeout or
/// cancel keeps the cart and the order, so the cashier can try again or take cash. Cash goes through the Development
/// payment stub until T24.
/// </summary>
public sealed class Checkout(CoffeeShopApi api, OrdersHubClient hub, TimeProvider clock)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);

    /// <summary>Longer than Payments' 90 s reader timeout, so the server's answer arrives first.</summary>
    public static readonly TimeSpan PaymentTimeout = TimeSpan.FromSeconds(120);

    /// <summary>How long to retry a start while Payments has not seen the order yet (409 order-not-ready).</summary>
    public static readonly TimeSpan OrderNotReadyWait = TimeSpan.FromSeconds(15);

    private CardTerminal? _terminal;

    public event Action? Changed;

    public CheckoutStep Step { get; private set; }

    public OrderResponse? Order { get; private set; }

    public string? Error { get; private set; }

    public PaymentMethod? Method { get; private set; }

    /// <summary>The card payment of the current attempt (status, tip, brand and last 4 once paid).</summary>
    public PaymentInfo? Payment { get; private set; }

    /// <summary>The reader the card payment runs on.</summary>
    public CardTerminal? Terminal => _terminal;

    public async Task PayAsync(Cart cart, PaymentMethod method, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(cart);
        if (!cart.CanPay || Step is CheckoutStep.Creating or CheckoutStep.AwaitingPayment)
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
                Set(CheckoutStep.AwaitingPayment);
                await api.SimulatePaymentAsync(Order.Id, method, ct);
            }

            Order = await WaitForPaidAsync(Order.Id, ct);
            if (Payment is { Status: PaymentStatus.Failed or PaymentStatus.Cancelled } failed)
            {
                Fail(FailureText(failed.FailureReason));
            }
            else if (Order.Status is OrderStatus.Paid or OrderStatus.InProgress or OrderStatus.Completed)
            {
                if (Payment is { } card)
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

    /// <summary>Back to a new order after the receipt choice, or back to the cart after a failure.</summary>
    public void Reset()
    {
        Order = null;
        Error = null;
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

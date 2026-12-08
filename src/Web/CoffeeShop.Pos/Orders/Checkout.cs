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
/// Ordering says <c>Paid</c>: pushed by <c>/hubs/orders</c>, with a poll every 2 s as fallback. Card and cash go
/// through the Development payment stub until T23/T24 add the real screens.
/// </summary>
public sealed class Checkout(CoffeeShopApi api, OrdersHubClient hub, TimeProvider clock)
{
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan PaymentTimeout = TimeSpan.FromSeconds(90);

    public event Action? Changed;

    public CheckoutStep Step { get; private set; }

    public OrderResponse? Order { get; private set; }

    public string? Error { get; private set; }

    public PaymentMethod? Method { get; private set; }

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

            Set(CheckoutStep.AwaitingPayment);
            await api.SimulatePaymentAsync(Order.Id, method, ct);
            Order = await WaitForPaidAsync(Order.Id, ct);
            if (Order.Status is OrderStatus.Paid or OrderStatus.InProgress or OrderStatus.Completed)
            {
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

    /// <summary>Back to a new order after the receipt choice.</summary>
    public void Reset()
    {
        Order = null;
        Error = null;
        Method = null;
        Set(CheckoutStep.Idle);
    }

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

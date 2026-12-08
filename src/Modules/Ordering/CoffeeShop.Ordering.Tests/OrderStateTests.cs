using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Ordering.Features.Orders;

namespace CoffeeShop.Ordering.Tests;

/// <summary>Every row of the T18 state table, including duplicates and out-of-order events.</summary>
public sealed class OrderStateTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 8, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_payment_that_covers_the_total_makes_a_pending_order_paid_once()
    {
        var order = NewOrder();
        var payment = Guid.CreateVersion7();

        Assert.Equal(Transition.Paid, order.RecordPayment(payment, PaymentMethod.Card, 9.80m, At));
        Assert.Equal(Transition.None, order.RecordPayment(payment, PaymentMethod.Card, 9.80m, At)); // duplicate
        Assert.Equal((OrderStatus.Paid, At, 9.80m), (order.Status, order.PaidAt, order.Covered));
    }

    [Fact]
    public void Partial_payments_add_up()
    {
        var order = NewOrder();

        Assert.Equal(Transition.PartlyPaid, order.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Card, 5.00m, At));
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.Equal(Transition.Paid, order.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Card, 4.80m, At));
    }

    [Fact]
    public void Cash_may_fall_short_by_the_rounding_increment_but_card_may_not()
    {
        var cash = NewOrder();
        var card = NewOrder();

        Assert.Equal(Transition.Paid, cash.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Cash, 9.78m, At)); // 9.80 rounded down
        Assert.Equal(Transition.PartlyPaid, card.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Card, 9.78m, At));
    }

    [Fact]
    public void A_paid_paper_slip_order_is_completed_at_once()
    {
        var order = NewOrder(PriceSource.PaperSlip);

        Assert.Equal(Transition.Completed, order.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Cash, 9.80m, At));
        Assert.Equal((OrderStatus.Completed, At, At), (order.Status, order.PaidAt, order.CompletedAt));
    }

    [Fact]
    public void Barista_events_move_a_paid_order_and_tolerate_any_order_of_arrival()
    {
        var inOrder = Paid();
        var readyFirst = Paid();

        Assert.Equal(Transition.Started, inOrder.Start(At));
        Assert.Equal(Transition.None, inOrder.Start(At)); // duplicate
        Assert.Equal(Transition.Completed, inOrder.Complete(At));
        Assert.Equal(Transition.None, inOrder.Complete(At));

        Assert.Equal(Transition.Completed, readyFirst.Complete(At));      // OrderReady before OrderInProgress
        Assert.Equal(Transition.None, readyFirst.Start(At));              // the late OrderInProgress changes nothing
        Assert.Equal((OrderStatus.Completed, (DateTimeOffset?)null), (readyFirst.Status, readyFirst.InProgressAt));
    }

    [Fact]
    public void Barista_events_do_not_move_a_pending_or_cancelled_order()
    {
        var pending = NewOrder();
        var cancelled = Paid();
        cancelled.Cancel(OrderCancelReason.CancelledByStaff, At);

        Assert.Equal(Transition.None, pending.Start(At));
        Assert.Equal(Transition.None, pending.Complete(At));
        Assert.Equal(Transition.None, cancelled.Complete(At));
        Assert.Equal((OrderStatus.Pending, OrderStatus.Cancelled), (pending.Status, cancelled.Status));
    }

    [Theory]
    [InlineData("Pending", false, false)]
    [InlineData("Paid", true, true)]
    [InlineData("InProgress", true, true)]
    public void Cancel_needs_a_manager_once_paid_and_reports_whether_it_was_paid(string status, bool needsManager, bool wasPaid)
    {
        var order = status == "Pending" ? NewOrder() : Paid();
        if (status == "InProgress")
        {
            order.Start(At);
        }

        Assert.Equal(needsManager, order.CancelNeedsManager);
        Assert.Equal(Transition.Cancelled, order.Cancel(OrderCancelReason.CancelledByStaff, At));
        Assert.Equal((OrderStatus.Cancelled, wasPaid, OrderCancelReason.CancelledByStaff), (order.Status, order.WasPaid, order.CancelReason));
        Assert.Equal(Transition.None, order.Cancel(OrderCancelReason.CancelledByCustomer, At));
    }

    [Fact]
    public void A_completed_order_is_not_cancelled()
    {
        var order = Paid();
        order.Complete(At);

        Assert.False(order.CanCancel);
        Assert.Equal(Transition.None, order.Cancel(OrderCancelReason.CancelledByStaff, At));
    }

    [Fact]
    public void A_payment_after_the_timeout_cancel_is_reported_for_a_refund_once()
    {
        var order = NewOrder();
        order.Cancel(OrderCancelReason.PaymentTimeout, At);
        var payment = Guid.CreateVersion7();

        Assert.Equal(Transition.PaidAfterCancel, order.RecordPayment(payment, PaymentMethod.Card, 9.80m, At));
        Assert.Equal(Transition.None, order.RecordPayment(payment, PaymentMethod.Card, 9.80m, At));
        Assert.Equal((OrderStatus.Cancelled, OrderCancelReason.PaymentTimeout), (order.Status, order.CancelReason));
    }

    [Fact]
    public void An_extra_payment_on_a_paid_order_changes_nothing()
    {
        var order = Paid();

        Assert.Equal(Transition.None, order.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Card, 1m, At));
        Assert.Equal(OrderStatus.Paid, order.Status);
    }

    private static Order Paid()
    {
        var order = NewOrder();
        order.RecordPayment(Guid.CreateVersion7(), PaymentMethod.Card, order.Total, At);
        return order;
    }

    private static Order NewOrder(PriceSource source = PriceSource.Server) => new()
    {
        Id = Guid.CreateVersion7(),
        StoreId = Guid.CreateVersion7(),
        Currency = "USD",
        Total = 9.80m,
        CashRoundingIncrement = 0.05m,
        PriceSource = source,
        RequestHash = "x",
        CreatedAt = At,
    };
}

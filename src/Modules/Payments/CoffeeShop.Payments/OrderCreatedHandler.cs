using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments;

/// <summary>
/// Scaffold flow: charges a new order with the fake gateway. T23 replaces this with Stripe Terminal, where the POS
/// starts the card payment and the order only tells Payments the amount due.
/// </summary>
internal sealed class OrderCreatedHandler(PaymentsDbContext db, IPaymentGateway gateway, IEventPublisher events, IOptions<PaymentsOptions> options) : IEventHandler<OrderCreated>
{
    public async Task HandleAsync(OrderCreated @event, MessageContext context, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.OrderId == @event.OrderId, cancellationToken);
        if (payment is null)
        {
            payment = new Payment { OrderId = @event.OrderId, StoreId = @event.StoreId, Amount = @event.Total, Currency = @event.Currency };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (options.Value.EnableDevStub)
        {
            return; // Development: the POS pays through the dev stub (DevPaymentStub)
        }

        if (payment.Status == PaymentStatus.Pending)
        {
            var result = await gateway.ChargeAsync(payment.OrderId, payment.Amount, payment.Currency, cancellationToken);
            payment.Status = result.Succeeded ? PaymentStatus.Succeeded : PaymentStatus.Failed;
            payment.ProviderReference = result.ProviderReference;
            payment.FailureReason = result.FailureReason;
            await db.SaveChangesAsync(cancellationToken);
        }

        // The inbox runs this handler once per message. The charge is the one outside call; the gateway is called with
        // the order id as idempotency key (T23), so a retry after a failure in between charges once.
        var key = payment.OrderId.ToString();
        if (payment.Status == PaymentStatus.Succeeded)
        {
            events.Publish(key, new PaymentSucceeded(
                payment.Id, payment.OrderId, PaymentMethod.Card, AmountDue: payment.Amount, AmountCollected: payment.Amount,
                RoundingAdjustment: 0m, TipAmount: 0m, payment.Currency, payment.ProviderReference, CardBrand: null, CardLast4: null, StaffId: null)
            { StoreId = payment.StoreId });
        }
        else if (payment.Status == PaymentStatus.Failed)
        {
            events.Publish(key, new PaymentFailed(
                payment.Id, payment.OrderId, PaymentMethod.Card, PaymentFailureReason.Declined, Retryable: true)
            { StoreId = payment.StoreId });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

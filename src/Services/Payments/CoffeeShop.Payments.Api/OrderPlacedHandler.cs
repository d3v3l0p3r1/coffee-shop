using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments.Api;

public sealed class OrderPlacedHandler(PaymentsDbContext db, IPaymentGateway gateway, IEventPublisher events) : IEventHandler<OrderPlaced>
{
    public async Task HandleAsync(OrderPlaced @event, CancellationToken cancellationToken)
    {
        var payment = await db.Payments.SingleOrDefaultAsync(p => p.OrderId == @event.OrderId, cancellationToken);
        if (payment is null)
        {
            payment = new Payment { OrderId = @event.OrderId, Amount = @event.Total, Currency = @event.Currency };
            db.Payments.Add(payment);
            await db.SaveChangesAsync(cancellationToken);
        }

        if (payment.Status == PaymentStatus.Pending)
        {
            var result = await gateway.ChargeAsync(payment.OrderId, payment.Amount, payment.Currency, cancellationToken);
            payment.Status = result.Succeeded ? PaymentStatus.Succeeded : PaymentStatus.Failed;
            payment.ProviderReference = result.ProviderReference;
            payment.FailureReason = result.FailureReason;
            await db.SaveChangesAsync(cancellationToken);
        }

        // Publishing again on redelivery is fine: Ordering ignores duplicates.
        var key = payment.OrderId.ToString();
        if (payment.Status == PaymentStatus.Succeeded)
            await events.PublishAsync(key, new PaymentCompleted(payment.Id, payment.OrderId, payment.Amount, payment.Currency), cancellationToken);
        else if (payment.Status == PaymentStatus.Failed)
            await events.PublishAsync(key, new PaymentFailed(payment.Id, payment.OrderId, payment.FailureReason ?? "Declined"), cancellationToken);
    }
}

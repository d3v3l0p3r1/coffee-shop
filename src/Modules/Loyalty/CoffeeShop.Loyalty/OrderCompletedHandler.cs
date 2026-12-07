using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts.Events;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Loyalty;

internal sealed class LoyaltyOptions
{
    /// <summary>Points earned per whole unit of currency spent.</summary>
    public int PointsPerCurrencyUnit { get; set; } = 1;
}

internal sealed class OrderCompletedHandler(LoyaltyDbContext db, IOptions<LoyaltyOptions> options) : IEventHandler<OrderCompleted>
{
    public async Task HandleAsync(OrderCompleted @event, MessageContext context, CancellationToken cancellationToken)
    {
        if (@event.CustomerId?.ToString() is not { } customerId)
        {
            return; // guest order
        }

        var account = await db.Accounts.FindAsync([customerId], cancellationToken);
        if (account is null)
        {
            account = new LoyaltyAccount { CustomerId = customerId };
            db.Accounts.Add(account);
        }

        if (account.Transactions.Any(t => t.OrderId == @event.OrderId))
        {
            return; // already awarded
        }

        var points = (int)Math.Floor(@event.Total) * options.Value.PointsPerCurrencyUnit;
        account.Points += points;
        account.Transactions.Add(new PointsTransaction { OrderId = @event.OrderId, Points = points, Reason = "Purchase" });
        await db.SaveChangesAsync(cancellationToken);
    }
}

using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty.Features.Points;

/// <summary>
/// Moves points: appends a <see cref="PointsEntry"/> and updates the <see cref="Balance"/> in the same unit of work.
/// The balance row carries <c>xmin</c>, so two concurrent moves for one customer cannot both win; the loser's handler
/// or request is retried.
/// </summary>
internal static class Ledger
{
    public static async Task<int> MoveAsync(
        LoyaltyDbContext db, Guid customerId, Guid storeId, int delta, PointsReason reason, DateTimeOffset now,
        Guid? orderId = null, Guid? redemptionId = null, CancellationToken ct = default)
    {
        var balance = await db.Balances.FindAsync([customerId], ct);
        if (balance is null)
        {
            balance = new Balance { CustomerId = customerId };
            db.Balances.Add(balance);
        }

        balance.Points += delta;
        balance.UpdatedAt = now;
        db.PointsEntries.Add(new PointsEntry
        {
            StoreId = storeId,
            CustomerId = customerId,
            OrderId = orderId,
            RedemptionId = redemptionId,
            Delta = delta,
            Reason = reason,
            At = now,
        });
        return balance.Points;
    }

    /// <summary>Balance minus the points held by reserved redemptions: what the customer can still spend.</summary>
    public static async Task<(int Points, int Available)> GetAsync(LoyaltyDbContext db, Guid customerId, CancellationToken ct)
    {
        var points = await db.Balances.AsNoTracking().Where(b => b.CustomerId == customerId).Select(b => b.Points).SingleOrDefaultAsync(ct);
        var held = await db.Redemptions.AsNoTracking()
            .Where(r => r.CustomerId == customerId && r.Status == Contracts.RedemptionStatus.Reserved)
            .SumAsync(r => r.PointsCost, ct);
        return (points, points - held);
    }

    /// <summary>Points for <paramref name="net"/> dollars: whole dollars × rate, rounded down, never below zero.</summary>
    public static int PointsFor(decimal net, int rate) => net <= 0 ? 0 : (int)decimal.Floor(net * rate);
}

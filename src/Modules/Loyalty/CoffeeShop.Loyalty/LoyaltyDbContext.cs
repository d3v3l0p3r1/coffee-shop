using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty;

/// <summary>
/// Points balance of one customer. Personal data lives only in the <c>loyalty</c> schema. Aggregate root, so
/// <c>xmin</c> guards it: a concurrent redeem fails instead of overspending points.
/// </summary>
internal sealed class LoyaltyAccount : IAggregateRoot
{
    public required string CustomerId { get; set; }
    public int Points { get; set; }
    public List<PointsTransaction> Transactions { get; set; } = [];
}

internal sealed class PointsTransaction
{
    public Guid? OrderId { get; set; }
    public int Points { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

internal sealed class LoyaltyDbContext(DbContextOptions<LoyaltyDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => LoyaltyModule.Name;

    public DbSet<LoyaltyAccount> Accounts => Set<LoyaltyAccount>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoyaltyAccount>(account =>
        {
            account.HasKey(x => x.CustomerId);
            account.Property(x => x.CustomerId).HasMaxLength(64);
            account.OwnsMany(x => x.Transactions, tx =>
            {
                tx.Property(t => t.Reason).HasMaxLength(100);
                tx.HasIndex(t => t.OrderId);
            });
        });
    }
}

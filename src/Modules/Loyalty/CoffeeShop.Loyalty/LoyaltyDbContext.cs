using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty;

/// <summary>Points balance of one customer. Personal data lives only in the <c>loyalty</c> schema.</summary>
internal sealed class LoyaltyAccount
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

internal sealed class LoyaltyDbContext(DbContextOptions<LoyaltyDbContext> options) : DbContext(options)
{
    public DbSet<LoyaltyAccount> Accounts => Set<LoyaltyAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(LoyaltyModule.Name);
        modelBuilder.Entity<LoyaltyAccount>(account =>
        {
            account.HasKey(x => x.CustomerId);
            account.Property(x => x.CustomerId).HasMaxLength(64);
            // Postgres row version: a concurrent redeem fails instead of overspending points.
            account.Property<uint>("xmin").HasColumnType("xid").ValueGeneratedOnAddOrUpdate().IsConcurrencyToken();
            account.OwnsMany(x => x.Transactions, tx =>
            {
                tx.Property(t => t.Reason).HasMaxLength(100);
                tx.HasIndex(t => t.OrderId);
            });
        });
    }
}

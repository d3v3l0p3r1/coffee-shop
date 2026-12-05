using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty.Api;

/// <summary>One document per customer in Cosmos DB, partitioned by customer id.</summary>
public sealed class LoyaltyAccount
{
    public required string CustomerId { get; set; }
    public int Points { get; set; }
    public List<PointsTransaction> Transactions { get; set; } = [];
}

public sealed class PointsTransaction
{
    public Guid? OrderId { get; set; }
    public int Points { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset At { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class LoyaltyDbContext(DbContextOptions<LoyaltyDbContext> options) : DbContext(options)
{
    public DbSet<LoyaltyAccount> Accounts => Set<LoyaltyAccount>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<LoyaltyAccount>(account =>
        {
            account.ToContainer("accounts");
            account.HasKey(x => x.CustomerId);
            account.HasPartitionKey(x => x.CustomerId);
            account.UseETagConcurrency();
            account.OwnsMany(x => x.Transactions);
        });
    }
}

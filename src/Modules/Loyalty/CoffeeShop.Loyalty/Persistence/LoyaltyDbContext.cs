using CoffeeShop.Loyalty.Features.Customers;
using CoffeeShop.Loyalty.Features.Points;
using CoffeeShop.Loyalty.Features.Rewards;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Loyalty;

/// <summary>
/// The <c>loyalty</c> schema (T36): the only schema with customer personal data (<c>customers</c>, <c>guest_contacts</c>).
/// Every other table refers to a customer by its random id only.
/// </summary>
internal sealed class LoyaltyDbContext(DbContextOptions<LoyaltyDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => LoyaltyModule.Name;

    /// <summary>Reward edits are audited (managers change what points buy).</summary>
    public override bool HasAuditLog => true;

    public DbSet<Customer> Customers => Set<Customer>();

    public DbSet<GuestContact> GuestContacts => Set<GuestContact>();

    public DbSet<PointsEntry> PointsEntries => Set<PointsEntry>();

    public DbSet<Balance> Balances => Set<Balance>();

    public DbSet<LoyaltyOrder> Orders => Set<LoyaltyOrder>();

    public DbSet<Reward> Rewards => Set<Reward>();

    public DbSet<Redemption> Redemptions => Set<Redemption>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>(customer =>
        {
            customer.ToTable("customers");
            customer.HasKey(c => c.Id);
            customer.Property(c => c.Id).ValueGeneratedNever();
            customer.HasIndex(c => c.ExternalObjectId).IsUnique();
            customer.HasIndex(c => c.Phone).IsUnique();
            customer.HasIndex(c => c.CardCode).IsUnique();
            customer.HasIndex(c => new { c.Status, c.LastActivityAt });
            customer.Property(c => c.FirstName).HasMaxLength(Customer.MaxFirstName);
            customer.Property(c => c.Email).HasMaxLength(Customer.MaxEmail);
            customer.Property(c => c.Phone).HasMaxLength(Customer.MaxPhone);
            customer.Property(c => c.CardCode).HasMaxLength(Customer.CardCodeLength);
            customer.Property(c => c.TermsVersion).HasMaxLength(20);
            customer.Property(c => c.Status).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<GuestContact>(guest =>
        {
            guest.ToTable("guest_contacts");
            guest.HasKey(g => g.Id);
            guest.Property(g => g.Id).ValueGeneratedNever();
            guest.HasIndex(g => g.OrderId).IsUnique();
            guest.HasIndex(g => g.ExpiresAt);
            guest.Property(g => g.Email).HasMaxLength(Customer.MaxEmail);
            guest.Property(g => g.Phone).HasMaxLength(Customer.MaxPhone);
        });

        modelBuilder.Entity<PointsEntry>(entry =>
        {
            entry.ToTable("points_ledger");
            entry.HasKey(e => e.Id);
            entry.Property(e => e.Id).ValueGeneratedNever();
            entry.HasIndex(e => new { e.CustomerId, e.At });
            entry.HasIndex(e => e.OrderId);
            entry.Property(e => e.Reason).HasConversion<string>().HasMaxLength(20);
        });

        modelBuilder.Entity<Balance>(balance =>
        {
            balance.ToTable("balances");
            balance.HasKey(b => b.CustomerId);
            balance.Property(b => b.CustomerId).ValueGeneratedNever();
        });

        modelBuilder.Entity<LoyaltyOrder>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.OrderId);
            order.Property(o => o.OrderId).ValueGeneratedNever();
            order.HasIndex(o => o.CustomerId);
        });

        modelBuilder.Entity<Reward>(reward =>
        {
            reward.ToTable("rewards");
            reward.HasKey(r => r.Id);
            reward.Property(r => r.Id).ValueGeneratedNever();
            reward.HasIndex(r => new { r.StoreId, r.IsActive });
            reward.Property(r => r.Name).HasMaxLength(Reward.MaxName);
            reward.Property(r => r.DiscountType).HasConversion<string>().HasMaxLength(20);
            reward.Property(r => r.UpdatedBy).HasMaxLength(100);
        });

        modelBuilder.Entity<Redemption>(redemption =>
        {
            redemption.ToTable("redemptions");
            redemption.HasKey(r => r.Id);
            redemption.Property(r => r.Id).ValueGeneratedNever();
            redemption.HasIndex(r => new { r.CustomerId, r.Status });
            redemption.HasIndex(r => new { r.Status, r.ExpiresAt });
            redemption.HasIndex(r => r.OrderId);
            redemption.Property(r => r.RewardName).HasMaxLength(Reward.MaxName);
            redemption.Property(r => r.DiscountType).HasConversion<string>().HasMaxLength(20);
            redemption.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
        });
    }
}

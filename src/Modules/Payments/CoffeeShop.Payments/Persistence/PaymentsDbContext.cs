using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Features.Terminals;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments;

/// <summary>Schema <c>payments</c> (T23). Kept 7 years: nothing is purged.</summary>
internal sealed class PaymentsDbContext(DbContextOptions<PaymentsDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => PaymentsModule.Name;

    public override bool HasAuditLog => true;

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<OrderSnapshot> OrderSnapshots => Set<OrderSnapshot>();

    public DbSet<Terminal> Terminals => Set<Terminal>();

    public DbSet<StoreReplica> StoreReplicas => Set<StoreReplica>();

    public DbSet<PspWebhookEvent> PspWebhookEvents => Set<PspWebhookEvent>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(payment =>
        {
            payment.Property(x => x.Id).ValueGeneratedNever();
            payment.Property(x => x.Method).HasConversion<string>().HasMaxLength(10);
            payment.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            payment.Property(x => x.FailureReason).HasConversion<string>().HasMaxLength(24);
            payment.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            payment.Property(x => x.PspReference).HasMaxLength(100);
            payment.Property(x => x.PspReaderId).HasMaxLength(100);
            payment.Property(x => x.CardBrand).HasMaxLength(20);
            payment.Property(x => x.CardLast4).HasMaxLength(4).IsFixedLength();
            payment.HasIndex(x => x.OrderId);
            payment.HasIndex(x => x.PspReference).IsUnique();

            // At most one open or succeeded payment per order: a second start or a double charge fails in the database.
            payment.HasIndex(x => x.OrderId, "ix_payments_order_id_active").IsUnique()
                .HasFilter("status IN ('Initiated', 'Processing', 'Succeeded')");
            payment.HasIndex(x => new { x.Status, x.CreatedAt });
        });

        modelBuilder.Entity<OrderSnapshot>(snapshot =>
        {
            snapshot.HasKey(x => x.OrderId);
            snapshot.Property(x => x.Channel).HasConversion<string>().HasMaxLength(10);
            snapshot.Property(x => x.ConsumptionMode).HasConversion<string>().HasMaxLength(10);
            snapshot.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            snapshot.Property(x => x.Lines).HasColumnType("jsonb");
            snapshot.Property(x => x.TaxRate).HasPrecision(9, 6);
            snapshot.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
        });

        modelBuilder.Entity<Terminal>(terminal =>
        {
            terminal.Property(x => x.Id).ValueGeneratedNever();
            terminal.Property(x => x.PspReaderId).HasMaxLength(100);
            terminal.Property(x => x.Label).HasMaxLength(60);
            terminal.HasIndex(x => x.PspReaderId).IsUnique();
        });

        modelBuilder.Entity<StoreReplica>(store =>
        {
            store.HasKey(x => x.StoreId);
            store.Property(x => x.TimeZone).HasMaxLength(64);
            store.Property(x => x.Payload).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PspWebhookEvent>(webhook =>
        {
            webhook.ToTable("psp_webhook_events");
            webhook.HasKey(x => x.EventId);
            webhook.Property(x => x.EventId).HasMaxLength(100);
            webhook.Property(x => x.Provider).HasMaxLength(20);
            webhook.Property(x => x.Type).HasMaxLength(100);
            webhook.Property(x => x.Payload).HasColumnType("jsonb");
        });
    }
}

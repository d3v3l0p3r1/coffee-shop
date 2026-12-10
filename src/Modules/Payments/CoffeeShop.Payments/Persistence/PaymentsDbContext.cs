using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Features.SalesTax;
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

    public DbSet<DrawerSession> DrawerSessions => Set<DrawerSession>();

    public DbSet<CashMovement> CashMovements => Set<CashMovement>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<Receipt> Receipts => Set<Receipt>();

    public DbSet<ReceiptCounter> ReceiptCounters => Set<ReceiptCounter>();

    public DbSet<DayClose> DayCloses => Set<DayClose>();

    public DbSet<SalesTaxSignoff> SalesTaxSignoffs => Set<SalesTaxSignoff>();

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
            payment.Property(x => x.StaffName).HasMaxLength(60);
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
            store.Property(x => x.CashRoundingIncrement).HasPrecision(4, 2).HasDefaultValue(0.05m);
            store.Property(x => x.CashMaxBill).HasPrecision(12, 2).HasDefaultValue(100.00m);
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

        modelBuilder.Entity<DrawerSession>(drawer =>
        {
            drawer.Property(x => x.Id).ValueGeneratedNever();
            drawer.Property(x => x.Notes).HasMaxLength(500);

            // One open drawer per device.
            drawer.HasIndex(x => new { x.StoreId, x.DeviceId }, "ix_drawer_sessions_store_id_device_id_open").IsUnique().HasFilter("closed_at IS NULL");
            drawer.HasIndex(x => x.OpenedAt);
        });

        modelBuilder.Entity<CashMovement>(movement =>
        {
            movement.Property(x => x.Id).ValueGeneratedNever();
            movement.Property(x => x.Type).HasConversion<string>().HasMaxLength(10);
            movement.Property(x => x.Reason).HasMaxLength(200);
            movement.HasIndex(x => x.DrawerSessionId);
            movement.HasOne<DrawerSession>().WithMany().HasForeignKey(x => x.DrawerSessionId);
        });

        modelBuilder.Entity<Refund>(refund =>
        {
            refund.Property(x => x.Id).ValueGeneratedNever();
            refund.Property(x => x.Method).HasConversion<string>().HasMaxLength(10);
            refund.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            refund.Property(x => x.Currency).HasMaxLength(3).IsFixedLength();
            refund.Property(x => x.Lines).HasColumnType("jsonb");
            refund.Property(x => x.Reason).HasMaxLength(200);
            refund.Property(x => x.PspRefundId).HasMaxLength(100);
            refund.Property(x => x.FailureMessage).HasMaxLength(200);
            refund.Ignore(x => x.Total);
            refund.HasIndex(x => x.OrderId);
            refund.HasIndex(x => x.PaymentId);
            refund.HasIndex(x => x.PspRefundId).IsUnique();
            refund.HasIndex(x => new { x.Status, x.CreatedAt });
            refund.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
            refund.Property(x => x.StaffName).HasMaxLength(60);
        });

        modelBuilder.Entity<Receipt>(receipt =>
        {
            receipt.Property(x => x.Id).ValueGeneratedNever();
            receipt.Property(x => x.ReceiptNumber).HasMaxLength(30);
            receipt.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            receipt.Property(x => x.DeliveredVia).HasConversion<string>().HasMaxLength(10);
            receipt.Property(x => x.Document).HasColumnType("jsonb");
            receipt.Property(x => x.PdfBlobPath).HasMaxLength(200);
            receipt.HasIndex(x => new { x.StoreId, x.ReceiptNumber }).IsUnique();
            receipt.HasIndex(x => x.OrderId);
            receipt.HasIndex(x => x.PaymentId, "ix_receipts_payment_id_sale").IsUnique().HasFilter("kind = 'Sale'");
            receipt.HasIndex(x => x.RefundId).IsUnique();
            receipt.HasIndex(x => x.CreatedAt, "ix_receipts_created_at_no_pdf").HasFilter("pdf_blob_path IS NULL");
            receipt.HasOne<Payment>().WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReceiptCounter>(counter => counter.HasKey(x => new { x.StoreId, x.Year }));

        modelBuilder.Entity<DayClose>(close =>
        {
            close.Property(x => x.Id).ValueGeneratedNever();
            close.Property(x => x.Status).HasConversion<string>().HasMaxLength(12);
            close.Property(x => x.Document).HasColumnType("jsonb");
            close.Property(x => x.ReopenReason).HasMaxLength(200);
            close.HasIndex(x => new { x.StoreId, x.BusinessDate, x.Version }).IsUnique();

            // One Z report in force per store and day; reopened versions stay as history.
            close.HasIndex(x => new { x.StoreId, x.BusinessDate }, "ix_day_closes_store_id_business_date_closed").IsUnique()
                .HasFilter("status = 'Closed'");
        });

        modelBuilder.Entity<SalesTaxSignoff>(signoff =>
        {
            signoff.Property(x => x.Id).ValueGeneratedNever();
            signoff.Property(x => x.Note).HasMaxLength(1000);
            signoff.HasIndex(x => new { x.StoreId, x.From, x.To });
        });
    }
}

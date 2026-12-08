using CoffeeShop.Ordering.Features.Orders;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Ordering;

internal sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => OrderingModule.Name;

    public DbSet<Order> Orders => Set<Order>();

    public DbSet<OrderLineRow> OrderLines => Set<OrderLineRow>();

    public DbSet<OrderPayment> OrderPayments => Set<OrderPayment>();

    public DbSet<OrderNumberCounter> OrderNumberCounters => Set<OrderNumberCounter>();

    public DbSet<MenuItemReplica> MenuItemReplicas => Set<MenuItemReplica>();

    public DbSet<StoreReplica> StoreReplicas => Set<StoreReplica>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.ToTable("orders");
            order.HasKey(o => o.Id);
            order.Property(o => o.Id).ValueGeneratedNever();
            order.Property(o => o.Channel).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.ConsumptionMode).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(o => o.CancelReason).HasConversion<string>().HasMaxLength(30);
            order.Property(o => o.PriceSource).HasConversion<string>().HasMaxLength(20).HasDefaultValue(PriceSource.Server).HasSentinel(PriceSource.Server);
            order.Property(o => o.TicketLabel).HasMaxLength(20);
            order.Property(o => o.Currency).HasMaxLength(3).IsFixedLength();
            order.Property(o => o.RequestHash).HasMaxLength(64);
            order.Property(o => o.TaxRate).HasPrecision(7, 5);
            foreach (var money in new[] { nameof(Order.Subtotal), nameof(Order.DiscountTotal), nameof(Order.TaxableSubtotal), nameof(Order.ExemptSubtotal), nameof(Order.TaxTotal), nameof(Order.Total), nameof(Order.CashRoundingIncrement) })
            {
                order.Property(money).HasPrecision(12, 2);
            }

            order.HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId).OnDelete(DeleteBehavior.Cascade);
            order.HasMany(o => o.Payments).WithOne().HasForeignKey(p => p.OrderId).OnDelete(DeleteBehavior.Cascade);
            order.Navigation(o => o.Lines).AutoInclude();
            order.Navigation(o => o.Payments).AutoInclude();
            order.HasIndex(o => new { o.StoreId, o.BusinessDate, o.OrderNumber });
            order.HasIndex(o => new { o.Status, o.CreatedAt });
        });

        modelBuilder.Entity<OrderLineRow>(line =>
        {
            line.ToTable("order_lines");
            line.HasKey(l => new { l.OrderId, l.Id });
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Name).HasMaxLength(100);
            line.Property(l => l.SizeCode).HasMaxLength(10);
            line.Property(l => l.Modifiers).HasColumnType("jsonb");
            line.Ignore(l => l.ModifierList);
            line.Property(l => l.TaxCategory).HasConversion<string>().HasMaxLength(30);
            line.Property(l => l.Station).HasConversion<string>().HasMaxLength(20);
            line.Property(l => l.Notes).HasMaxLength(100);
            line.Property(l => l.UnitPrice).HasPrecision(12, 2);
            line.Property(l => l.LineDiscount).HasPrecision(12, 2);
            line.Property(l => l.LineTotal).HasPrecision(12, 2);
        });

        modelBuilder.Entity<OrderPayment>(payment =>
        {
            payment.ToTable("order_payments");
            payment.HasKey(p => p.PaymentId);
            payment.Property(p => p.PaymentId).ValueGeneratedNever();
            payment.Property(p => p.Amount).HasPrecision(12, 2);
            payment.Property(p => p.Method).HasConversion<string>().HasMaxLength(10);
        });

        modelBuilder.Entity<OrderNumberCounter>(counter =>
        {
            counter.ToTable("order_number_counters");
            counter.HasKey(c => new { c.StoreId, c.BusinessDate });
        });

        modelBuilder.Entity<MenuItemReplica>(replica =>
        {
            replica.ToTable("menu_item_replicas");
            replica.HasKey(r => new { r.StoreId, r.MenuItemId });
            replica.Property(r => r.Payload).HasColumnType("jsonb");
        });

        modelBuilder.Entity<StoreReplica>(replica =>
        {
            replica.ToTable("store_replicas");
            replica.HasKey(r => r.StoreId);
            replica.Property(r => r.StoreId).ValueGeneratedNever();
            replica.Property(r => r.Payload).HasColumnType("jsonb");
        });
    }
}

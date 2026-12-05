using CoffeeShop.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Ordering.Api;

public enum OrderStatus { Placed, Paid, Preparing, Ready, Completed, Cancelled }

public sealed class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string? CustomerId { get; set; }
    public Guid StoreId { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Placed;
    public string? CancelReason { get; set; }
    public string Currency { get; set; } = "EUR";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<OrderItem> Items { get; set; } = [];
    public decimal Total => Items.Sum(i => i.UnitPrice * i.Quantity);

    public IReadOnlyList<OrderLine> ToLines() =>
        Items.Select(i => new OrderLine(i.MenuItemId, i.Name, i.Size, i.Quantity, i.UnitPrice)).ToList();
}

public sealed class OrderItem
{
    public Guid MenuItemId { get; set; }
    public required string Name { get; set; }
    public required string Size { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : DbContext(options)
{
    public DbSet<Order> Orders => Set<Order>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(x => x.Currency).HasMaxLength(3);
            order.Property(x => x.CustomerId).HasMaxLength(64);
            order.Ignore(x => x.Total);
            order.HasIndex(x => new { x.StoreId, x.Status });
            order.OwnsMany(x => x.Items, item =>
            {
                item.Property(i => i.Name).HasMaxLength(100);
                item.Property(i => i.Size).HasMaxLength(20);
                item.Property(i => i.UnitPrice).HasPrecision(10, 2);
            });
        });
    }
}

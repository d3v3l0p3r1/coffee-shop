using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Ordering;

internal enum OrderStatus { Placed, Paid, Preparing, Ready, Completed, Cancelled }

internal sealed class Order
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid? CustomerId { get; set; }

    /// <summary>Number called out at pickup. TODO(T18): daily counter per store; 0 until then.</summary>
    public int Number { get; set; }

    public Guid StoreId { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Placed;
    public string? CancelReason { get; set; }
    public string Currency { get; set; } = "USD";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public List<OrderItem> Items { get; set; } = [];
    public decimal Total => Items.Sum(i => i.UnitPrice * i.Quantity);

    /// <summary>Allowed manual status changes. Paid comes from Payments; a declined card leaves the order Placed (pending).</summary>
    public static bool CanMove(OrderStatus from, OrderStatus to) => (from, to) switch
    {
        (OrderStatus.Paid, OrderStatus.Preparing) => true,
        (OrderStatus.Preparing, OrderStatus.Ready) => true,
        (OrderStatus.Ready, OrderStatus.Completed) => true,
        _ => false,
    };

    // TODO(T18): modifiers, discounts, tax category, station and notes come with the real ordering model.
    public IReadOnlyList<OrderLine> ToLines() =>
    [
        .. Items.Select(i => new OrderLine(
            i.LineId, i.MenuItemId, i.Name, i.Size, i.Quantity, i.UnitPrice, [], i.UnitPrice * i.Quantity,
            TaxCategory.PreparedFoodAndDrink, Taxable: true, ComboId: null, Station.Bar, Notes: null)),
    ];
}

internal sealed class OrderItem
{
    public Guid LineId { get; set; } = Guid.CreateVersion7();
    public Guid MenuItemId { get; set; }
    public required string Name { get; set; }
    public required string Size { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

internal sealed class OrderingDbContext(DbContextOptions<OrderingDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => OrderingModule.Name;

    public DbSet<Order> Orders => Set<Order>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Order>(order =>
        {
            order.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            order.Property(x => x.Currency).HasMaxLength(3);
            order.Ignore(x => x.Total);
            order.HasIndex(x => new { x.StoreId, x.Status });
            order.OwnsMany(x => x.Items, item =>
            {
                item.Property(i => i.Name).HasMaxLength(100);
                item.Property(i => i.Size).HasMaxLength(20);
                item.Property(i => i.UnitPrice).HasPrecision(12, 2);
            });
        });
    }
}

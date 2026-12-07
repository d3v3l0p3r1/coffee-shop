using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Inventory;

/// <summary>Stock of one ingredient (beans, milk, cups...) in one store.</summary>
internal sealed class StockItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid StoreId { get; set; }
    public required string Ingredient { get; set; }
    public required string Unit { get; set; }
    public decimal Quantity { get; set; }
    public decimal ReorderThreshold { get; set; }
}

/// <summary>How much of an ingredient one menu item size uses, e.g. Cappuccino/Medium uses 18 g beans.</summary>
internal sealed class RecipeComponent
{
    public Guid MenuItemId { get; set; }
    public required string Size { get; set; }
    public required string Ingredient { get; set; }
    public decimal Amount { get; set; }
}

/// <summary>Orders already deducted, so a redelivered OrderCompleted is not counted twice.</summary>
internal sealed class ProcessedOrder
{
    public Guid OrderId { get; set; }
    public DateTimeOffset ProcessedAt { get; set; } = DateTimeOffset.UtcNow;
}

internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => InventoryModule.Name;

    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<RecipeComponent> Recipes => Set<RecipeComponent>();
    public DbSet<ProcessedOrder> ProcessedOrders => Set<ProcessedOrder>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StockItem>(stock =>
        {
            stock.HasIndex(x => new { x.StoreId, x.Ingredient }).IsUnique();
            stock.Property(x => x.Ingredient).HasMaxLength(100);
            stock.Property(x => x.Unit).HasMaxLength(20);
            stock.Property(x => x.Quantity).HasPrecision(12, 3);
            stock.Property(x => x.ReorderThreshold).HasPrecision(12, 3);
        });
        modelBuilder.Entity<RecipeComponent>(recipe =>
        {
            recipe.HasKey(x => new { x.MenuItemId, x.Size, x.Ingredient });
            recipe.Property(x => x.Size).HasMaxLength(20);
            recipe.Property(x => x.Ingredient).HasMaxLength(100);
            recipe.Property(x => x.Amount).HasPrecision(12, 3);
        });
        modelBuilder.Entity<ProcessedOrder>().HasKey(x => x.OrderId);
    }
}

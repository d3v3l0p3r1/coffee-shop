using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Api;

public sealed class MenuItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string Category { get; set; }
    public bool IsAvailable { get; set; } = true;
    public List<MenuItemSize> Sizes { get; set; } = [];
}

public sealed class MenuItemSize
{
    public required string Size { get; set; }
    public decimal Price { get; set; }
}

public sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MenuItem>(item =>
        {
            item.Property(x => x.Name).HasMaxLength(100);
            item.Property(x => x.Category).HasMaxLength(50);
            item.OwnsMany(x => x.Sizes, size =>
            {
                size.Property(s => s.Size).HasMaxLength(20);
                size.Property(s => s.Price).HasPrecision(10, 2);
            });
        });
    }

    public async Task SeedAsync()
    {
        if (await MenuItems.AnyAsync()) return;

        MenuItems.AddRange(
            new MenuItem { Name = "Espresso", Category = "Coffee", Sizes = [new() { Size = "Single", Price = 2.50m }, new() { Size = "Double", Price = 3.20m }] },
            new MenuItem { Name = "Cappuccino", Category = "Coffee", Sizes = [new() { Size = "Small", Price = 3.80m }, new() { Size = "Medium", Price = 4.40m }, new() { Size = "Large", Price = 4.90m }] },
            new MenuItem { Name = "Flat White", Category = "Coffee", Sizes = [new() { Size = "Regular", Price = 4.20m }] },
            new MenuItem { Name = "Croissant", Category = "Bakery", Sizes = [new() { Size = "Regular", Price = 2.90m }] });
        await SaveChangesAsync();
    }
}

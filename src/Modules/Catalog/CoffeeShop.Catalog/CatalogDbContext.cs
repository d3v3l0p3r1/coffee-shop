using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog;

internal sealed class MenuItem
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string? Description { get; set; }
    public required string Category { get; set; }
    public bool IsAvailable { get; set; } = true;

    /// <summary>Increases by 1 per change; consumers ignore events with an older version.</summary>
    public long Version { get; set; }

    public List<MenuItemSize> Sizes { get; set; } = [];
}

internal sealed class MenuItemSize
{
    public required string Size { get; set; }
    public decimal Price { get; set; }
}

internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => CatalogModule.Name;

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MenuItem>(item =>
        {
            item.Property(x => x.Name).HasMaxLength(100);
            item.Property(x => x.Category).HasMaxLength(50);
            item.OwnsMany(x => x.Sizes, size =>
            {
                size.Property(s => s.Size).HasMaxLength(20);
                size.Property(s => s.Price).HasPrecision(12, 2);
            });
        });
    }
}

using CoffeeShop.Catalog.Features.Staff;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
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

    /// <summary>Admin changes (staff now; menu and prices with T16) are written to <c>catalog.audit_log</c>.</summary>
    public override bool HasAuditLog => true;

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    public DbSet<StaffMember> Staff => Set<StaffMember>();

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

        modelBuilder.Entity<StaffMember>(staff =>
        {
            staff.ToTable("staff", t => t.HasCheckConstraint(
                "ck_staff_role", $"role in ({string.Join(",", CoffeeShopRoles.Staff.Select(r => $"'{r}'"))})"));
            staff.Property(s => s.Id).ValueGeneratedNever();
            staff.Property(s => s.DisplayName).HasMaxLength(StaffValidator.MaxDisplayNameLength);
            staff.Property(s => s.Role).HasMaxLength(16);
            staff.Property(s => s.UpdatedBy).HasMaxLength(64);
            staff.Property(s => s.FailedAttempts).HasDefaultValue(0);
            staff.Property(s => s.IsActive).HasDefaultValue(true);
            staff.HasIndex(s => new { s.StoreId, s.IsActive });
            staff.HasIndex(s => s.EntraObjectId).HasFilter("entra_object_id IS NOT NULL");
        });
    }
}

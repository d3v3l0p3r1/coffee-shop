using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Catalog.Features.Staff;
using CoffeeShop.Catalog.Features.Stores;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog;

internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => CatalogModule.Name;

    /// <summary>Admin changes (staff, menu, prices, recipes) are written to <c>catalog.audit_log</c>.</summary>
    public override bool HasAuditLog => true;

    public DbSet<Store> Stores => Set<Store>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<MenuItem> MenuItems => Set<MenuItem>();

    public DbSet<ModifierGroup> ModifierGroups => Set<ModifierGroup>();

    public DbSet<ModifierOption> ModifierOptions => Set<ModifierOption>();

    public DbSet<DepletedIngredient> DepletedIngredients => Set<DepletedIngredient>();

    public DbSet<StaffMember> Staff => Set<StaffMember>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        ConfigureMenu(modelBuilder);
        ConfigureStores(modelBuilder);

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

    private static void ConfigureStores(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Store>(store =>
        {
            store.ToTable("stores", t =>
            {
                t.HasCheckConstraint("ck_stores_cash_max_bill", "cash_max_bill > 0");
                t.HasCheckConstraint("ck_stores_cash_rounding_increment", "cash_rounding_increment > 0 AND cash_rounding_increment <= 1");
            });
            store.Property(s => s.Id).ValueGeneratedNever();
            store.Property(s => s.Name).HasMaxLength(StoreValidator.MaxNameLength);
            store.Property(s => s.AddressLine1).HasMaxLength(StoreValidator.MaxTextLength);
            store.Property(s => s.City).HasMaxLength(StoreValidator.MaxTextLength);
            store.Property(s => s.State).HasMaxLength(2).IsFixedLength();
            store.Property(s => s.PostalCode).HasMaxLength(10);
            store.Property(s => s.Code).HasMaxLength(StoreValidator.MaxStoreCodeLength);
            store.Property(s => s.Phone).HasMaxLength(StoreValidator.MaxPhoneLength);
            store.Property(s => s.TimeZone).HasMaxLength(64);
            store.Property(s => s.Currency).HasMaxLength(3).IsFixedLength();
            store.Property(s => s.TaxJurisdiction).HasMaxLength(StoreValidator.MaxCodeLength);
            store.Property(s => s.CertificateOfAuthority).HasMaxLength(StoreValidator.MaxCodeLength);
            store.Property(s => s.ReceiptFooter).HasMaxLength(StoreValidator.MaxFooterLength);
            store.Property(s => s.OpeningHours).HasColumnType("jsonb");
            store.Property(s => s.UpdatedBy).HasMaxLength(64);
            store.HasMany(s => s.TaxRates).WithOne().HasForeignKey(r => r.StoreId).OnDelete(DeleteBehavior.Cascade);
            store.HasMany(s => s.TaxRules).WithOne().HasForeignKey(r => r.StoreId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<StoreTaxRate>(rate =>
        {
            rate.ToTable("store_tax_rates", t => t.HasCheckConstraint("ck_store_tax_rates_rate", "rate >= 0 AND rate < 1"));
            rate.HasKey(r => new { r.StoreId, r.EffectiveFrom });
            rate.Property(r => r.Rate).HasPrecision(7, 5);
        });

        modelBuilder.Entity<StoreTaxRule>(rule =>
        {
            rule.ToTable("store_tax_rules");
            rule.HasKey(r => new { r.StoreId, r.TaxCategory, r.ConsumptionMode });
            rule.Property(r => r.TaxCategory).HasConversion<string>().HasMaxLength(32);
            rule.Property(r => r.ConsumptionMode).HasConversion<string>().HasMaxLength(16);
        });
    }

    private static void ConfigureMenu(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Category>(category =>
        {
            category.ToTable("categories");
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(MenuValidator.MaxNameLength);
            category.Property(c => c.UpdatedBy).HasMaxLength(64);
            category.HasIndex(c => new { c.StoreId, c.SortOrder });
        });

        modelBuilder.Entity<MenuItem>(item =>
        {
            item.ToTable("menu_items");
            item.Property(i => i.Id).ValueGeneratedNever();
            item.Property(i => i.Name).HasMaxLength(MenuValidator.MaxNameLength);
            item.Property(i => i.Description).HasMaxLength(MenuValidator.MaxDescriptionLength);
            item.Property(i => i.TaxCategory).HasConversion<string>().HasMaxLength(32);
            item.Property(i => i.Station).HasConversion<string>().HasMaxLength(16);
            item.Property(i => i.AvailabilityReason).HasConversion<string>().HasMaxLength(32);
            item.Property(i => i.AvailabilityNote).HasMaxLength(MenuValidator.MaxReasonLength);
            item.Property(i => i.ImagePath).HasMaxLength(200);
            item.Property(i => i.UpdatedBy).HasMaxLength(64);
            item.HasOne<Category>().WithMany().HasForeignKey(i => i.CategoryId).OnDelete(DeleteBehavior.Restrict);
            item.HasIndex(i => new { i.StoreId, i.CategoryId });
            item.HasMany(i => i.Sizes).WithOne().HasForeignKey(s => s.MenuItemId).OnDelete(DeleteBehavior.Cascade);
            item.HasMany(i => i.ModifierGroups).WithOne().HasForeignKey(g => g.MenuItemId).OnDelete(DeleteBehavior.Cascade);
            item.HasMany(i => i.ComboComponents).WithOne().HasForeignKey(c => c.ComboItemId).OnDelete(DeleteBehavior.Cascade);
            item.HasMany(i => i.RecipeLines).WithOne().HasForeignKey(r => r.MenuItemId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MenuItemSize>(size =>
        {
            size.ToTable("menu_item_sizes");
            size.HasKey(s => new { s.MenuItemId, s.SizeCode });
            size.Property(s => s.SizeCode).HasMaxLength(MenuValidator.MaxSizeCodeLength);
            size.Property(s => s.Name).HasMaxLength(MenuValidator.MaxNameLength);
        });

        modelBuilder.Entity<ModifierGroup>(group =>
        {
            group.ToTable("modifier_groups", t => t.HasCheckConstraint("ck_modifier_groups_select", "min_select >= 0 AND min_select <= max_select"));
            group.Property(g => g.Id).ValueGeneratedNever();
            group.Property(g => g.Name).HasMaxLength(MenuValidator.MaxNameLength);
            group.Property(g => g.UpdatedBy).HasMaxLength(64);
            group.HasMany(g => g.Options).WithOne().HasForeignKey(o => o.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ModifierOption>(option =>
        {
            option.ToTable("modifier_options");
            option.Property(o => o.Id).ValueGeneratedNever();
            option.Property(o => o.Name).HasMaxLength(MenuValidator.MaxNameLength);
            option.HasMany(o => o.Effects).WithOne().HasForeignKey(e => e.OptionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MenuItemModifierGroup>(link =>
        {
            link.ToTable("menu_item_modifier_groups");
            link.HasKey(l => new { l.MenuItemId, l.GroupId });
            link.HasOne<ModifierGroup>().WithMany().HasForeignKey(l => l.GroupId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ComboComponent>(component =>
        {
            component.ToTable("combo_components", t => t.HasCheckConstraint("ck_combo_components_quantity", "quantity > 0"));
            component.HasKey(c => new { c.ComboItemId, c.ComponentItemId });
            component.Property(c => c.SizeCode).HasMaxLength(MenuValidator.MaxSizeCodeLength);
            component.HasOne<MenuItem>().WithMany().HasForeignKey(c => c.ComponentItemId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RecipeLine>(line =>
        {
            line.ToTable("recipe_lines", t => t.HasCheckConstraint("ck_recipe_lines_unit", "unit in ('g','ml','pcs')"));
            line.HasKey(l => new { l.MenuItemId, l.SizeCode, l.IngredientId });
            line.Property(l => l.SizeCode).HasMaxLength(MenuValidator.MaxSizeCodeLength);
            line.Property(l => l.Quantity).HasPrecision(12, 3);
            line.Property(l => l.Unit).HasMaxLength(3);
            line.HasIndex(l => l.IngredientId);
        });

        modelBuilder.Entity<ModifierEffect>(effect =>
        {
            effect.ToTable("modifier_effects");
            effect.HasKey(e => new { e.OptionId, e.IngredientId });
            effect.Property(e => e.QuantityDelta).HasPrecision(12, 3);
            effect.HasIndex(e => e.IngredientId);
        });

        modelBuilder.Entity<DepletedIngredient>(depleted =>
        {
            depleted.ToTable("depleted_ingredients");
            depleted.HasKey(d => new { d.StoreId, d.IngredientId });
        });
    }
}

using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Persistence.Tests;

/// <summary>A sample entity that uses every data rule.</summary>
[Audited]
internal sealed class MenuPrice : Entity, IStoreScoped, IAuditable, IAggregateRoot
{
    public Guid StoreId { get; set; }

    public required string ItemName { get; set; }

    public Money UnitPrice { get; set; }

    public decimal Weight { get; set; }

    public DateTimeOffset ValidFrom { get; set; }

    [AuditIgnore]
    public string? Secret { get; set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }
}

internal sealed class AlphaDbContext(DbContextOptions<AlphaDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => "alpha";

    public override bool HasAuditLog => true;

    public DbSet<MenuPrice> Prices => Set<MenuPrice>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
    }
}

internal sealed class BetaDbContext(DbContextOptions<BetaDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => "beta";

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
    }
}

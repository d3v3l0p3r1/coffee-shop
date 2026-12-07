using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Persistence.Tests;

/// <summary>A sample entity that uses every data rule.</summary>
internal sealed class MenuPrice : Entity, IStoreScoped, IAuditable, IAggregateRoot
{
    public Guid StoreId { get; set; }

    public required string ItemName { get; set; }

    public Money UnitPrice { get; set; }

    public decimal Weight { get; set; }

    public DateTimeOffset ValidFrom { get; set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public string? UpdatedBy { get; private set; }
}

/// <summary>Same table name in two modules: each must get its own table in its own schema.</summary>
internal sealed class OutboxMessage
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Topic { get; set; }
}

internal sealed class AlphaDbContext(DbContextOptions<AlphaDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => "alpha";

    public DbSet<MenuPrice> Prices => Set<MenuPrice>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<OutboxMessage>().ToTable("outbox_messages");
}

internal sealed class BetaDbContext(DbContextOptions<BetaDbContext> options) : CoffeeShopDbContext(options)
{
    public override string Schema => "beta";

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void ConfigureModel(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<OutboxMessage>().ToTable("outbox_messages");
}

using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace CoffeeShop.Persistence;

/// <summary>
/// Base class of every module DbContext. Applies the data rules (plan §8.4): all tables in the module's schema,
/// snake_case names (set in <see cref="PersistenceExtensions.AddModuleDbContext{TContext}"/>), decimals as
/// <c>numeric(12,2)</c>, <see cref="Money"/> as amount + <c>char(3)</c> currency, store filter on
/// <see cref="IStoreScoped"/> entities and <c>xmin</c> concurrency on <see cref="IAggregateRoot"/>s.
/// </summary>
public abstract class CoffeeShopDbContext(DbContextOptions options) : DbContext(options)
{
    /// <summary>The module's schema, e.g. <c>ordering</c>. Constant per context type (the model is cached per type).</summary>
    public abstract string Schema { get; }

    /// <summary>
    /// Whether the module keeps an <c>audit_log</c> table (modules with admin endpoints: Catalog, Payments, Inventory).
    /// Changes to <see cref="AuditedAttribute"/> entities are then logged on save. Constant per context type.
    /// </summary>
    public virtual bool HasAuditLog => false;

    /// <summary>Store of the current scope. Read by the query filter on every query.</summary>
    protected internal Guid? CurrentStoreId => CurrentStore?.StoreId;

    private ICurrentStore? CurrentStore =>
        this.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>()?.ApplicationServiceProvider?.GetService(typeof(ICurrentStore)) as ICurrentStore;

    /// <inheritdoc />
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        ArgumentNullException.ThrowIfNull(configurationBuilder);
        configurationBuilder.Properties<decimal>().HavePrecision(12, 2);
        configurationBuilder.ComplexProperties<Money>();
    }

    /// <inheritdoc />
    protected sealed override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        ConfigureModel(modelBuilder);
        ConfigureOutbox(modelBuilder);
        if (HasAuditLog)
        {
            ConfigureAuditLog(modelBuilder);
        }

        foreach (var entity in modelBuilder.Model.GetEntityTypes().Where(e => !e.IsOwned() && e.BaseType is null).ToList())
        {
            ConfigureMoney(entity);
            if (typeof(IStoreScoped).IsAssignableFrom(entity.ClrType))
            {
                modelBuilder.Entity(entity.ClrType).HasQueryFilter(StoreFilter(entity.ClrType));
            }

            if (typeof(IAggregateRoot).IsAssignableFrom(entity.ClrType))
            {
                modelBuilder.Entity(entity.ClrType).Property<uint>("xmin")
                    .HasColumnName("xmin").HasColumnType("xid").IsRowVersion();
            }
        }
    }

    /// <summary>The module's model. Called by <see cref="OnModelCreating"/> after the schema is set.</summary>
    protected abstract void ConfigureModel(ModelBuilder modelBuilder);

    // Outbox and inbox (T09): in every module schema, so the business change, the events it causes and the record
    // of a handled message commit in one transaction.
    private static void ConfigureOutbox(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OutboxMessage>(outbox =>
        {
            outbox.ToTable("outbox_messages");
            outbox.HasKey(m => m.Id);
            outbox.Property(m => m.Id).ValueGeneratedNever();
            outbox.Property(m => m.Sequence).UseIdentityAlwaysColumn();
            outbox.Property(m => m.Payload).HasColumnType("jsonb");
            outbox.Property(m => m.Headers).HasColumnType("jsonb");
            outbox.Property(m => m.Attempts).HasDefaultValue(0);
            outbox.HasIndex(m => new { m.CreatedAt, m.Sequence }).HasFilter("sent_at IS NULL").HasDatabaseName("ix_outbox_messages_unsent");
            outbox.HasIndex(m => m.SentAt).HasFilter("sent_at IS NOT NULL").HasDatabaseName("ix_outbox_messages_sent_at");
        });
        modelBuilder.Entity<ProcessedMessage>(inbox =>
        {
            inbox.ToTable("processed_messages");
            inbox.HasKey(m => new { m.MessageId, m.Consumer });
            inbox.HasIndex(m => m.ProcessedAt);
        });
    }

    private static void ConfigureAuditLog(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<AuditLogEntry>(audit =>
        {
            audit.ToTable("audit_log");
            audit.HasKey(a => a.Id);
            audit.Property(a => a.Id).ValueGeneratedNever();
            audit.Property(a => a.ActorId).HasMaxLength(64);
            audit.Property(a => a.ActorRole).HasMaxLength(32);
            audit.Property(a => a.ApprovedBy).HasMaxLength(64);
            audit.Property(a => a.Action).HasMaxLength(16);
            audit.Property(a => a.Entity).HasMaxLength(100);
            audit.Property(a => a.EntityId).HasMaxLength(100);
            audit.Property(a => a.Before).HasColumnType("jsonb");
            audit.Property(a => a.After).HasColumnType("jsonb");
            audit.HasIndex(a => new { a.StoreId, a.At });
            audit.HasIndex(a => new { a.Entity, a.EntityId });
        });

    private static void ConfigureMoney(IMutableEntityType entity)
    {
        foreach (var money in entity.GetComplexProperties().Where(p => p.ClrType == typeof(Money) || p.ClrType == typeof(Money?)))
        {
            money.ComplexType.FindProperty(nameof(Money.Amount))!.SetColumnType("numeric(12,2)");
            var currency = money.ComplexType.FindProperty(nameof(Money.Currency))!;
            currency.SetMaxLength(3);
            currency.SetIsFixedLength(true);
        }
    }

    // e => e.StoreId == this.CurrentStoreId   (EF evaluates CurrentStoreId per query)
    private LambdaExpression StoreFilter(Type entityType)
    {
        var e = Expression.Parameter(entityType, "e");
        var storeId = Expression.Convert(Expression.Property(e, nameof(IStoreScoped.StoreId)), typeof(Guid?));
        var current = Expression.Property(Expression.Constant(this), nameof(CurrentStoreId));
        return Expression.Lambda(Expression.Equal(storeId, current), e);
    }
}

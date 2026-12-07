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

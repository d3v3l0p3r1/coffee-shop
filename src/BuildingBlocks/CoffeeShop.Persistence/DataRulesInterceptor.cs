using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeeShop.Persistence;

/// <summary>
/// On save: rejects non-UTC <see cref="DateTimeOffset"/> values, fills <see cref="IAuditable"/> columns and the
/// <see cref="IStoreScoped.StoreId"/> of new rows from the current store when it is empty.
/// </summary>
internal sealed class DataRulesInterceptor(TimeProvider clock, ICurrentActor? user = null, ICurrentStore? store = null) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = clock.GetUtcNow();
        foreach (var entry in context.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified))
        {
            if (entry.Entity is IAuditable)
            {
                if (entry.State == EntityState.Added)
                {
                    entry.Property(nameof(IAuditable.CreatedAt)).CurrentValue = now;
                }

                entry.Property(nameof(IAuditable.UpdatedAt)).CurrentValue = now;
                entry.Property(nameof(IAuditable.UpdatedBy)).CurrentValue = user?.UserId;
            }

            if (entry is { State: EntityState.Added, Entity: IStoreScoped { StoreId: var storeId } }
                && storeId == Guid.Empty && store?.StoreId is { } current)
            {
                entry.Property(nameof(IStoreScoped.StoreId)).CurrentValue = current;
            }

            EnsureUtc(entry);
        }
    }

    private static void EnsureUtc(EntityEntry entry)
    {
        foreach (var property in entry.Properties)
        {
            if (property.CurrentValue is DateTimeOffset { Offset.Ticks: not 0 } value)
            {
                throw new InvalidOperationException(
                    $"{entry.Metadata.ClrType.Name}.{property.Metadata.Name} = {value:O} is not UTC. Store timestamps in UTC; " +
                    "convert to the store's time zone only for display and reports.");
            }
        }
    }
}

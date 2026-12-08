using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace CoffeeShop.Persistence;

/// <summary>
/// Marks an entity whose inserts, updates and deletes are written to the module's <c>audit_log</c> in the same
/// transaction (T14). The module's DbContext must set <see cref="CoffeeShopDbContext.HasAuditLog"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class AuditedAttribute : Attribute;

/// <summary>Keeps a property of an <see cref="AuditedAttribute"/> entity out of the audit log (secrets, hashes).</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute;

/// <summary>A row of the module's <c>audit_log</c>: who changed what, with the values before and after.</summary>
public sealed class AuditLogEntry
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid StoreId { get; init; }

    /// <summary>Staff id, or Entra object id; <see langword="null"/> for system work.</summary>
    public string? ActorId { get; init; }

    public string? ActorRole { get; init; }

    /// <summary>Manager who approved the change with an override token, if any.</summary>
    public string? ApprovedBy { get; init; }

    /// <summary><c>create</c>, <c>update</c> or <c>delete</c>.</summary>
    public required string Action { get; init; }

    /// <summary>Entity type name, e.g. <c>Staff</c>.</summary>
    public required string Entity { get; init; }

    public required string EntityId { get; init; }

    /// <summary>Changed properties before the change (jsonb); <see langword="null"/> for <c>create</c>.</summary>
    public string? Before { get; init; }

    /// <summary>Changed properties after the change (jsonb); <see langword="null"/> for <c>delete</c>.</summary>
    public string? After { get; init; }

    public DateTimeOffset At { get; init; }
}

/// <summary>
/// Adds an <see cref="AuditLogEntry"/> per changed <see cref="AuditedAttribute"/> entity on save, so the change and
/// its audit row commit together. Runs after <see cref="DataRulesInterceptor"/>. Only the properties that changed are
/// recorded (all of them for create and delete); <see cref="AuditIgnoreAttribute"/> properties and the
/// <see cref="IAuditable"/> columns never are.
/// </summary>
internal sealed class AuditInterceptor(TimeProvider clock, ICurrentActor? actor = null, ICurrentStore? store = null) : SaveChangesInterceptor
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly HashSet<string> AuditableColumns =
        [nameof(IAuditable.CreatedAt), nameof(IAuditable.UpdatedAt), nameof(IAuditable.UpdatedBy)];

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
        if (context is not CoffeeShopDbContext { HasAuditLog: true })
        {
            return;
        }

        var now = clock.GetUtcNow();
        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                && e.Metadata.ClrType.IsDefined(typeof(AuditedAttribute), inherit: true))
            .ToList();

        foreach (var entry in entries)
        {
            // The audit row itself says who and when, so the IAuditable columns are left out: an update that only
            // touches them or ignored properties (e.g. a failed PIN counter) writes no row. Complex properties (Money)
            // are recorded per part: "unitPrice.amount", "unitPrice.currency".
            var properties = Properties(entry)
                .Where(p => !AuditableColumns.Contains(p.Name)
                    && p.Entry.Metadata.PropertyInfo?.IsDefined(typeof(AuditIgnoreAttribute), inherit: true) != true
                    && !p.Ignored)
                .Where(p => entry.State != EntityState.Modified || (p.Entry.IsModified && !ValuesEqual(p.Entry.OriginalValue, p.Entry.CurrentValue)))
                .ToList();
            if (properties.Count == 0)
            {
                continue;
            }

            context.Add(new AuditLogEntry
            {
                StoreId = (entry.Entity as IStoreScoped)?.StoreId ?? store?.StoreId ?? Guid.Empty,
                ActorId = actor?.UserId,
                ActorRole = actor?.Role,
                ApprovedBy = actor?.ApprovedBy,
                Action = entry.State switch { EntityState.Added => "create", EntityState.Deleted => "delete", _ => "update" },
                Entity = entry.Metadata.ClrType.Name,
                EntityId = KeyOf(entry),
                Before = entry.State == EntityState.Added ? null : Serialize(properties, p => p.OriginalValue),
                After = entry.State == EntityState.Deleted ? null : Serialize(properties, p => p.CurrentValue),
                At = now,
            });
        }
    }

    private static IEnumerable<(string Name, PropertyEntry Entry, bool Ignored)> Properties(EntityEntry entry)
    {
        foreach (var property in entry.Properties.Where(p => !p.Metadata.IsShadowProperty()))
        {
            yield return (property.Metadata.Name, property, false);
        }

        foreach (var complex in entry.ComplexProperties)
        {
            var ignored = complex.Metadata.PropertyInfo?.IsDefined(typeof(AuditIgnoreAttribute), inherit: true) == true;
            foreach (var part in complex.Properties)
            {
                yield return ($"{complex.Metadata.Name}.{part.Metadata.Name}", part, ignored);
            }
        }
    }

    private static bool ValuesEqual(object? before, object? after) =>
        before is byte[] a && after is byte[] b ? a.AsSpan().SequenceEqual(b) : Equals(before, after);

    private static string KeyOf(EntityEntry entry) =>
        string.Join(",", entry.Metadata.FindPrimaryKey()?.Properties.Select(p => entry.Property(p.Name).CurrentValue?.ToString()) ?? []);

    private static string Serialize(List<(string Name, PropertyEntry Entry, bool Ignored)> properties, Func<PropertyEntry, object?> value) =>
        JsonSerializer.Serialize(properties.ToDictionary(p => CamelCase(p.Name), p => value(p.Entry)), Json);

    private static string CamelCase(string path) =>
        string.Join('.', path.Split('.').Select(JsonNamingPolicy.CamelCase.ConvertName));
}

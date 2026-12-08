namespace CoffeeShop.Persistence;

/// <summary>Base class for entities: the id is a UUIDv7, so ids sort by creation time.</summary>
public abstract class Entity
{
    public Guid Id { get; protected init; } = Guid.CreateVersion7();
}

/// <summary>An entity that belongs to one store. Queries only see the current store's rows.</summary>
public interface IStoreScoped
{
    Guid StoreId { get; }
}

/// <summary>An aggregate root: gets Postgres <c>xmin</c> as optimistic concurrency token.</summary>
public interface IAggregateRoot;

/// <summary>Audit columns, filled on save.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; }

    DateTimeOffset UpdatedAt { get; }

    string? UpdatedBy { get; }
}

/// <summary>The store the current request or message belongs to (token claim <c>store_id</c>, or the event's store).</summary>
public interface ICurrentStore
{
    Guid? StoreId { get; }
}

/// <summary>
/// Who changes data in the current scope, as the persistence layer records it (<c>updated_by</c>, <c>audit_log</c>).
/// <see langword="null"/> for system work. The rich request identity (roles, device, staff) is
/// <c>CoffeeShop.Security.ICurrentUser</c> (T14); the host copies it into <see cref="ScopeContext"/>.
/// </summary>
public interface ICurrentActor
{
    /// <summary>Staff id, or the Entra object id when no staff member is signed in.</summary>
    string? UserId { get; }

    /// <summary>Effective role of the actor, e.g. <c>Cashier</c>.</summary>
    string? Role { get; }

    /// <summary>Manager who approved the action with an override token (refunds, voids), if any.</summary>
    string? ApprovedBy { get; }
}

/// <summary>
/// Settable store and actor for one DI scope. Request middleware (T14) and the message consumer (T08) set them;
/// tests set them directly.
/// </summary>
public sealed class ScopeContext : ICurrentStore, ICurrentActor
{
    public Guid? StoreId { get; set; }

    public string? UserId { get; set; }

    public string? Role { get; set; }

    public string? ApprovedBy { get; set; }
}

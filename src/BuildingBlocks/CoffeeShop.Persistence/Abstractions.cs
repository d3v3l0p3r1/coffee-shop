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

/// <summary>The user behind the current request (T14). <see langword="null"/> for system work.</summary>
public interface ICurrentUser
{
    string? UserId { get; }
}

/// <summary>
/// Settable store and user for one DI scope. Request middleware (T14) and the message consumer (T08) set them;
/// tests set them directly.
/// </summary>
public sealed class ScopeContext : ICurrentStore, ICurrentUser
{
    public Guid? StoreId { get; set; }

    public string? UserId { get; set; }
}

using CoffeeShop.Bad.Contracts;
using CoffeeShop.Catalog;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Bad;

public sealed class BadModule : IModule
{
    public string Name => "bad";

    // Rule 1: depends on another module's implementation project.
    public static Type Neighbour => typeof(CatalogModule);

    public void Register(IHostApplicationBuilder builder)
    {
    }

    public void Map(WebApplication app)
    {
    }
}

/// <summary>Rule 5: a second public type in an implementation project.</summary>
public sealed class PublicHelper;

/// <summary>Rule 4: a DbContext without the module's schema.</summary>
internal sealed class BadDbContext(DbContextOptions<BadDbContext> options) : DbContext(options)
{
    public DbSet<Thing> Things => Set<Thing>();
}

internal sealed class Thing
{
    public Guid Id { get; set; }
}

/// <summary>Rule 6: handles an event its own module publishes.</summary>
internal sealed class BadEventHandler : IEventHandler<BadEvent>
{
    public Task HandleAsync(BadEvent @event, MessageContext context, CancellationToken cancellationToken) => Task.CompletedTask;
}

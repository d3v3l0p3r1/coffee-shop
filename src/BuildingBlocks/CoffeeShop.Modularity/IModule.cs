using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Modularity;

/// <summary>
/// A module of the modular monolith. The host loads modules through this contract only, so a module can
/// later move into its own service (T44) without changing other modules.
/// </summary>
/// <remarks>
/// Implementations must be public, sealed and have a parameterless constructor. The module class is the only
/// public type of a module implementation project (architecture test).
/// </remarks>
public interface IModule
{
    /// <summary>Lower-case name: Postgres schema, Kafka consumer group, route prefix <c>/api/&lt;name&gt;</c>.</summary>
    string Name { get; }

    /// <summary>Whether the module is on when <c>Modules:&lt;Name&gt;:Enabled</c> is not configured.</summary>
    bool EnabledByDefault => true;

    /// <summary>Query interfaces (from the module's <c>.Contracts</c>) that this module registers for others.</summary>
    IReadOnlyCollection<Type> ProvidedQueries => [];

    /// <summary>Query interfaces of other modules that this module needs.</summary>
    IReadOnlyCollection<Type> RequiredQueries => [];

    /// <summary>
    /// Route prefixes besides <c>/api/&lt;name&gt;</c> that the module maps (T15): its SignalR hub (<c>/hubs/kds</c>) or
    /// an anonymous webhook (<c>/webhooks/psp</c>). Any other route fails at startup.
    /// </summary>
    IReadOnlyCollection<string> ExtraRoutePrefixes => [];

    /// <summary>Registers DbContext, handlers, query implementations and options. Not called when disabled.</summary>
    void Register(IHostApplicationBuilder builder);

    /// <summary>Maps endpoints under <c>/api/&lt;name&gt;</c> and hubs under <c>/hubs/&lt;name&gt;</c>. Not called when disabled.</summary>
    void Map(WebApplication app);
}

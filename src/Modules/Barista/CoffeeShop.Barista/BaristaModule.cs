using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Barista;

/// <summary>Barista module: the drink and food ticket queue for the barista display (KDS). Built in T19.</summary>
public sealed class BaristaModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "barista";

    string IModule.Name => Name;

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => ["/hubs/kds"];   // SignalR hub (T19)

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Empty module: services and endpoints arrive with its task (Barista: T19, Notifications: T38).
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
    }
}

using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Notifications;

/// <summary>Notifications module: email, SMS and push messages to customers and staff. Phase 2 (T38), so it is switched off by default (<c>Modules:Notifications:Enabled=false</c>).</summary>
public sealed class NotificationsModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "notifications";

    string IModule.Name => Name;

    /// <inheritdoc />
    public bool EnabledByDefault => false;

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

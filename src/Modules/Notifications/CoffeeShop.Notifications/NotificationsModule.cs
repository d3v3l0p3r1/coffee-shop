using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Notifications;

/// <summary>Notifications module: email, SMS and push messages to customers and staff. Phase 2 (T38), so it is switched off by default (<c>Modules:Notifications:Enabled=false</c>).</summary>
public static class NotificationsModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "notifications";

    /// <summary>Registers the module's services when <c>Modules:Notifications:Enabled</c> is true (default false).</summary>
    public static IHostApplicationBuilder AddNotificationsModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Empty module: services and endpoints arrive with its task (Barista: T19, Notifications: T38).
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/notifications</c>.</summary>
    public static WebApplication MapNotificationsModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app;
    }
}

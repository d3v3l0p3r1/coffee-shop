using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Barista;

/// <summary>Barista module: the drink and food ticket queue for the barista display (KDS). Built in T19.</summary>
public static class BaristaModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "barista";

    /// <summary>Registers the module's services when <c>Modules:Barista:Enabled</c> is true (default).</summary>
    public static IHostApplicationBuilder AddBaristaModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Empty module: services and endpoints arrive with its task (Barista: T19, Notifications: T38).
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/barista</c>.</summary>
    public static WebApplication MapBaristaModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app;
    }
}

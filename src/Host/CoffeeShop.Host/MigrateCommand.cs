using CoffeeShop.Persistence;

namespace CoffeeShop.Host;

/// <summary>
/// <c>CoffeeShop.Host migrate [--module &lt;name&gt;]</c>: creates each enabled module's schema if missing and applies
/// its migrations, one module after the other in the fixed module order, then exits 0 (ok) or 1 (failed).
/// The AppHost runs it before the host starts; in Azure it runs as a Container Apps job (T12).
/// The host never migrates on startup.
/// </summary>
internal static class MigrateCommand
{
    public static Task<int> MigrateModulesAsync(this WebApplication app, string[] args)
    {
        var index = Array.IndexOf(args, "--module");
        var module = index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        return MigrationRunner.MigrateAsync(app.Services, app.Logger, module, app.Lifetime.ApplicationStopping);
    }
}

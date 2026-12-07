using CoffeeShop.Modularity;

namespace CoffeeShop.Host;

/// <summary>
/// <c>CoffeeShop.Host migrate</c>: runs every enabled module's database migrations, then exits.
/// The AppHost runs it before the host starts; in Azure it runs as a Container Apps job (T12).
/// The host never migrates on startup.
/// </summary>
internal static partial class MigrateCommand
{
    public static Task<int> MigrateModulesAsync(this WebApplication app)
    {
        var modules = app.Services.GetRequiredService<ModuleCatalog>().Enabled;
        // T06 adds the migration runner (schema per module, Database.MigrateAsync in a fixed order).
        LogNothingToMigrate(app.Logger, string.Join(", ", modules.Select(m => m.Name)));
        return Task.FromResult(0);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "No migrations yet (T06). Enabled modules: {Modules}")]
    private static partial void LogNothingToMigrate(ILogger logger, string modules);
}

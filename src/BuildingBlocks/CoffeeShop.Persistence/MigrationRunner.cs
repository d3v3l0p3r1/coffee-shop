using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Persistence;

/// <summary>
/// Runs module migrations: for each registered module DbContext (in registration order, which is the host's
/// fixed module order) create the schema if missing, apply its migrations, then run the module's
/// <see cref="IModuleDataSeed"/>s. Used by <c>CoffeeShop.Host migrate</c>.
/// </summary>
public static partial class MigrationRunner
{
    /// <summary>Migrates every registered module, or only <paramref name="onlySchema"/>. Returns the process exit code.</summary>
    public static async Task<int> MigrateAsync(IServiceProvider services, ILogger logger, string? onlySchema, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(logger);

        var contexts = services.GetServices<ModuleDbContext>()
            .Where(c => onlySchema is null || string.Equals(c.Schema, onlySchema, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (onlySchema is not null && contexts.Count == 0)
        {
            LogUnknownModule(logger, onlySchema);
            return 1;
        }

        foreach (var module in contexts)
        {
            try
            {
                await using var scope = services.CreateAsyncScope();
                var db = (DbContext)scope.ServiceProvider.GetRequiredService(module.ContextType);
                // The schema must exist before EF creates its history table in it.
                if (!SchemaName().IsMatch(module.Schema))
                {
                    throw new InvalidOperationException($"Invalid schema name '{module.Schema}'.");
                }

#pragma warning disable EF1003 // schema name validated above; identifiers cannot be SQL parameters
                await db.Database.ExecuteSqlRawAsync("create schema if not exists \"" + module.Schema + "\"", cancellationToken);
#pragma warning restore EF1003
                var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                await db.Database.MigrateAsync(cancellationToken);
                LogMigrated(logger, module.Schema, pending.Count);
                foreach (var seed in services.GetServices<IModuleDataSeed>().Where(s => s.Schema == module.Schema))
                {
                    await using var seedScope = services.CreateAsyncScope();
                    await seed.SeedAsync(seedScope.ServiceProvider, cancellationToken);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex, module.Schema);
                return 1;
            }
        }

        return 0;
    }

    [GeneratedRegex("^[a-z_][a-z0-9_]*$")]
    private static partial Regex SchemaName();

    [LoggerMessage(Level = LogLevel.Information, Message = "Schema {Schema}: applied {Count} migration(s)")]
    private static partial void LogMigrated(ILogger logger, string schema, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Schema {Schema}: migration failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string schema);

    [LoggerMessage(Level = LogLevel.Error, Message = "No enabled module with schema {Schema}")]
    private static partial void LogUnknownModule(ILogger logger, string schema);
}

/// <summary>
/// Reference data a module needs in every environment (e.g. Catalog's first store), written by the <c>migrate</c>
/// command right after the module's migrations. Unlike data in a migration it goes through the module's own code, so
/// it is audited and publishes its events through the outbox. Must be idempotent: it runs on every migrate.
/// Register as a singleton; <see cref="SeedAsync"/> gets a fresh scope.
/// </summary>
public interface IModuleDataSeed
{
    /// <summary>Schema (= module name) the seed belongs to.</summary>
    string Schema { get; }

    Task SeedAsync(IServiceProvider scope, CancellationToken cancellationToken);
}

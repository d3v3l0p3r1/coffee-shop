using System.Globalization;
using CoffeeShop.Messaging;
using CoffeeShop.Persistence;

namespace CoffeeShop.Host;

/// <summary>
/// <c>CoffeeShop.Host restore-module --module &lt;schema&gt; --from "&lt;connection string&gt;" [--rewind-consumers-to &lt;UTC time&gt;] [--apply]</c>:
/// restores one module's schema from a point-in-time restored server into the live database
/// (<see cref="ModuleRestore"/>, runbook <c>docs/runbooks/postgres-pitr-restore.md</c>, T34). Without <c>--apply</c>
/// it only compares row counts. With <c>--rewind-consumers-to</c> (the restore time) it also moves the module's
/// consumer group back to that time, so the module handles again the events it received after it. Run with the host
/// stopped, as a Container Apps job (the migrate job with other arguments) inside the VNet.
/// Exit codes: 0 done, 1 failed, 2 usage.
/// </summary>
internal static partial class RestoreModuleCommand
{
    public static async Task<int> RestoreModuleAsync(this WebApplication app, string[] args)
    {
        var schema = Option(args, "--module");
        var from = Option(args, "--from");
        var rewind = Option(args, "--rewind-consumers-to");
        var apply = args.Contains("--apply");
        DateTimeOffset rewindTo = default;
        if (schema is null || from is null
            || (rewind is not null && !DateTimeOffset.TryParse(rewind, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out rewindTo)))
        {
            LogUsage(app.Logger);
            return 2;
        }

        if (!app.Services.GetServices<ModuleDbContext>().Any(m => string.Equals(m.Schema, schema, StringComparison.Ordinal)))
        {
            LogUnknownModule(app.Logger, schema);
            return 1;
        }

        var connectionString = app.Configuration.GetConnectionString("coffeeshop");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogNoConnection(app.Logger);
            return 1;
        }

        var entraAuth = PostgresDataSources.UsesEntraAuth(app.Configuration);
        var ct = app.Lifetime.ApplicationStopping;
        try
        {
            await using var source = PostgresDataSources.Create(from, entraAuth);
            await using var target = PostgresDataSources.Create(connectionString, entraAuth);
            var clock = app.Services.GetRequiredService<TimeProvider>();
            var report = await ModuleRestore.RestoreAsync(source, target, schema, apply, app.Logger, clock, ct);
            foreach (var table in report.Tables)
            {
                LogTable(app.Logger, schema, table.Name, table.SourceRows, table.TargetRows);
            }

            if (!report.Applied)
            {
                LogDryRun(app.Logger, schema);
                return 0;
            }

            if (rewind is not null)
            {
                try
                {
                    var moved = await app.Services.GetRequiredService<ConsumerGroupRewinder>().RewindAsync(schema, rewindTo, ct);
                    LogRewound(app.Logger, schema, moved.Count);
                }
                catch (InvalidOperationException)
                {
                    LogNoConsumers(app.Logger, schema);
                }
            }

            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(app.Logger, ex, schema);
            return 1;
        }
    }

    private static string? Option(string[] args, string name)
    {
        var index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Usage: restore-module --module <schema> --from \"<connection string>\" [--rewind-consumers-to <UTC time>] [--apply]")]
    private static partial void LogUsage(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "No enabled module with schema {Schema}")]
    private static partial void LogUnknownModule(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Error, Message = "ConnectionStrings:coffeeshop is not set")]
    private static partial void LogNoConnection(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Schema}.{Table}: {SourceRows} rows in the restored server, {TargetRows} in the live database")]
    private static partial void LogTable(ILogger logger, string schema, string table, long sourceRows, long targetRows);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Schema {Schema}: dry run, nothing changed. Add --apply to restore")]
    private static partial void LogDryRun(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Information, Message = "Consumer group {Group}: {Partitions} partition(s) rewound")]
    private static partial void LogRewound(ILogger logger, string group, int partitions);

    [LoggerMessage(Level = LogLevel.Information, Message = "Module {Schema} has no event consumers; nothing to rewind")]
    private static partial void LogNoConsumers(ILogger logger, string schema);

    [LoggerMessage(Level = LogLevel.Error, Message = "Schema {Schema}: restore failed")]
    private static partial void LogFailed(ILogger logger, Exception exception, string schema);
}

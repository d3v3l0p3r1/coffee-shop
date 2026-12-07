using System.Text.RegularExpressions;
using CoffeeShop.Persistence;
using Npgsql;

namespace CoffeeShop.Host;

/// <summary>
/// <c>CoffeeShop.Host bootstrap-db --principal &lt;managed identity name&gt;</c>: run once per environment by the
/// <c>job-coffeeshop-pg-bootstrap</c> Container Apps job, as the Postgres Entra administrator identity
/// (<c>id-coffeeshop-pgadmin</c>), inside the VNet. Creates the Entra role of the host identity and grants it
/// <c>CONNECT</c> and <c>CREATE</c> on the <c>coffeeshop</c> database, so <c>migrate</c> can create module schemas.
/// Idempotent. Same statements as <c>infra/scripts/pg-bootstrap.sql</c>.
/// </summary>
internal static partial class BootstrapDatabaseCommand
{
    public static async Task<int> BootstrapDatabaseAsync(this WebApplication app, string[] args)
    {
        var index = Array.IndexOf(args, "--principal");
        var principal = index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        if (principal is null || !RoleName().IsMatch(principal))
        {
            LogUsage(app.Logger);
            return 2;
        }

        var connectionString = app.Configuration.GetConnectionString("coffeeshop");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            LogNoConnection(app.Logger);
            return 1;
        }

        // pgaadauth_create_principal lives in the `postgres` database; grants are per database.
        var admin = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString;
        var entraAuth = PostgresDataSources.UsesEntraAuth(app.Configuration);
        var ct = app.Lifetime.ApplicationStopping;
        await using (var postgres = PostgresDataSources.Create(admin, entraAuth))
        {
            await using var exists = postgres.CreateCommand("SELECT 1 FROM pg_roles WHERE rolname = $1");
            exists.Parameters.Add(new NpgsqlParameter { Value = principal });
            if (await exists.ExecuteScalarAsync(ct) is null)
            {
                await using var create = postgres.CreateCommand("SELECT * FROM pgaadauth_create_principal($1, false, false)");
                create.Parameters.Add(new NpgsqlParameter { Value = principal });
                await create.ExecuteNonQueryAsync(ct);
                LogCreated(app.Logger, principal);
            }

            // Role names cannot be parameters; the name was validated above.
#pragma warning disable CA2100
            await using var grant = postgres.CreateCommand($"GRANT CONNECT, CREATE, TEMPORARY ON DATABASE coffeeshop TO \"{principal}\"");
#pragma warning restore CA2100
            await grant.ExecuteNonQueryAsync(ct);
        }

        LogGranted(app.Logger, principal);
        return 0;
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}$")]
    private static partial Regex RoleName();

    [LoggerMessage(Level = LogLevel.Error, Message = "Usage: bootstrap-db --principal <managed identity name> (lower case, digits, hyphens)")]
    private static partial void LogUsage(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "ConnectionStrings:coffeeshop is not set")]
    private static partial void LogNoConnection(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Created Entra role {Principal}")]
    private static partial void LogCreated(ILogger logger, string principal);

    [LoggerMessage(Level = LogLevel.Information, Message = "Granted CONNECT, CREATE on coffeeshop to {Principal}")]
    private static partial void LogGranted(ILogger logger, string principal);
}

using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace CoffeeShop.Persistence;

/// <summary>
/// Builds Npgsql data sources. With <c>Postgres:EntraAuth=true</c> (Azure) the password is an Entra ID token of the
/// managed identity (<c>AZURE_CLIENT_ID</c>), refreshed before it expires; the connection string has no password.
/// </summary>
public static class PostgresDataSources
{
    /// <summary>Configuration key that turns on Entra ID authentication.</summary>
    public const string EntraAuthKey = "Postgres:EntraAuth";

    private const string Scope = "https://ossrdbms-aad.database.windows.net/.default";
    private static readonly Lazy<TokenCredential> Credential = new(() => new DefaultAzureCredential());

    /// <summary>Whether <see cref="EntraAuthKey"/> is set.</summary>
    public static bool UsesEntraAuth(IConfiguration configuration) => configuration.GetValue<bool>(EntraAuthKey);

    /// <summary>A data source for <paramref name="connectionString"/>, with token passwords when <paramref name="entraAuth"/>.</summary>
    public static NpgsqlDataSource Create(string connectionString, bool entraAuth)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        if (entraAuth)
        {
            builder.UsePeriodicPasswordProvider(
                async (_, ct) => (await Credential.Value.GetTokenAsync(new TokenRequestContext([Scope]), ct)).Token,
                successRefreshInterval: TimeSpan.FromMinutes(50),
                failureRefreshInterval: TimeSpan.FromSeconds(10));
        }

        return builder.Build();
    }
}

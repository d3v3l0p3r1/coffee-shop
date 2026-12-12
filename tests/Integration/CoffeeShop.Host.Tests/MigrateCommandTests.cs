using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Host.Tests;

[Trait("Category", "Integration")]
public sealed class MigrateCommandTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => new(_postgres.StartAsync());

    public ValueTask DisposeAsync() => _postgres.DisposeAsync();

    [Fact]
    public async Task Migrate_creates_one_schema_per_enabled_module_and_the_host_never_migrates_on_startup()
    {
        await using var host = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(web => web.UseSetting("ConnectionStrings:coffeeshop", _postgres.GetConnectionString()));
        using var client = host.CreateClient();   // starts the host normally

        Assert.Empty(await ModuleSchemasAsync());

        Assert.Equal(0, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, "ordering", Ct));
        Assert.Equal(["ordering"], await ModuleSchemasAsync());

        Assert.Equal(0, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, onlySchema: null, Ct));
        Assert.Equal(["barista", "catalog", "inventory", "ordering", "payments"], await ModuleSchemasAsync()); // Loyalty is off
        Assert.Contains("ordering.orders", await TablesAsync());
        Assert.Contains("ordering.__ef_migrations_history", await TablesAsync());

        // Running it again is a no-op; an unknown module fails.
        Assert.Equal(0, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, onlySchema: null, Ct));
        Assert.Equal(1, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, "nope", Ct));
    }

    [Fact]
    public async Task Loyalty_migration_works_when_the_module_is_on()
    {
        await using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
            .UseSetting("ConnectionStrings:coffeeshop", _postgres.GetConnectionString())
            .UseSetting("Modules:Loyalty:Enabled", "true"));
        _ = host.Services;

        Assert.Equal(0, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, "loyalty", Ct));
        var tables = await TablesAsync();
        Assert.Contains("loyalty.customers", tables);
        Assert.Contains("loyalty.points_ledger", tables);
        Assert.DoesNotContain("loyalty.accounts", tables); // the scaffold's table, dropped by the Customers migration (T36)
    }

    private async Task<List<string>> ModuleSchemasAsync() =>
        [.. (await QueryAsync("select nspname from pg_namespace where nspname not like 'pg_%' and nspname not in ('public', 'information_schema') order by 1"))];

    private Task<List<string>> TablesAsync() =>
        QueryAsync("select table_schema || '.' || table_name from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')");

    private async Task<List<string>> QueryAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_postgres.GetConnectionString());
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var result = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }
}

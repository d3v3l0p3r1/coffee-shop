using System.Diagnostics;
using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Host.Tests;

/// <summary>
/// The single-module restore path of T34, rehearsed on one Postgres: the database <c>restored</c> plays the server
/// restored to a point in time, <c>postgres</c> the live database that has moved on since.
/// </summary>
[Trait("Category", "Integration")]
public sealed class RestoreModuleCommandTests : IAsyncLifetime
{
    private static readonly Guid Store = Guid.Parse("0193f0a0-0000-7000-8000-000000000001");

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Live => _postgres.GetConnectionString();

    private string Restored => new NpgsqlConnectionStringBuilder(Live) { Database = "restored" }.ConnectionString;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync(Ct);
        await ExecuteAsync(Live, "create database restored");
        foreach (var database in new[] { Live, Restored })
        {
            await using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.UseSetting("ConnectionStrings:coffeeshop", database));
            Assert.Equal(0, await MigrationRunner.MigrateAsync(host.Services, NullLogger.Instance, onlySchema: null, Ct));
        }

        // At the restore time: three orders with two lines each. Since then the live database got a fourth order
        // and lost (by a bad statement) the lines of the first one.
        for (var n = 1; n <= 3; n++)
        {
            await InsertOrderAsync(Restored, n);
            await InsertOrderAsync(Live, n);
        }

        await InsertOrderAsync(Live, 4);
        await ExecuteAsync(Live, $"delete from ordering.order_lines where order_id = '{OrderId(1)}'");
    }

    public ValueTask DisposeAsync() => _postgres.DisposeAsync();

    [Fact]
    public async Task A_dry_run_only_compares_and_apply_restores_one_module_keeping_the_previous_rows()
    {
        var catalogBefore = await CountsAsync(Live, "catalog");

        var (dryRun, dryOutput) = await RunAsync("restore-module", "--module", "ordering", "--from", Restored);
        Assert.True(dryRun == 0, dryOutput);
        Assert.Contains("dry run", dryOutput, StringComparison.Ordinal);
        Assert.Equal(4, await ScalarAsync(Live, "select count(*) from ordering.orders"));

        var (code, output) = await RunAsync("restore-module", "--module", "ordering", "--from", Restored, "--apply");
        Assert.True(code == 0, output);

        Assert.Equal(await CountsAsync(Restored, "ordering"), await CountsAsync(Live, "ordering"));
        Assert.Equal(6, await ScalarAsync(Live, "select count(*) from ordering.order_lines"));
        Assert.Equal(0, await ScalarAsync(Live, $"select count(*) from ordering.orders where id = '{OrderId(4)}'"));
        Assert.Equal(catalogBefore, await CountsAsync(Live, "catalog")); // other modules untouched

        var backup = (await ListAsync(Live, "select nspname from pg_namespace where nspname like 'ordering_pre_restore_%'")).Single();
        Assert.Equal(4, await ScalarAsync(Live, $"select count(*) from {backup}.orders"));
        Assert.Equal(6, await ScalarAsync(Live, $"select count(*) from {backup}.order_lines")); // 4 orders, the first without lines
        Assert.Equal(
            await ListAsync(Restored, "select migration_id from ordering.__ef_migrations_history order by 1"),
            await ListAsync(Live, "select migration_id from ordering.__ef_migrations_history order by 1"));
    }

    [Theory]
    [InlineData("catalog")]
    [InlineData("payments")]
    [InlineData("barista")]
    [InlineData("inventory")]
    public async Task Every_module_schema_can_be_restored(string schema)
    {
        var (code, output) = await RunAsync("restore-module", "--module", schema, "--from", Restored, "--apply");

        Assert.True(code == 0, output);
        Assert.Equal(await CountsAsync(Restored, schema), await CountsAsync(Live, schema));
    }

    [Fact]
    public async Task A_restored_server_on_other_migrations_is_refused_and_nothing_changes()
    {
        await ExecuteAsync(Restored, "delete from ordering.__ef_migrations_history where migration_id = (select max(migration_id) from ordering.__ef_migrations_history)");

        var (code, output) = await RunAsync("restore-module", "--module", "ordering", "--from", Restored, "--apply");

        Assert.True(code == 1, output);
        Assert.Contains("Migrate the restored server", output, StringComparison.Ordinal);
        Assert.Equal(4, await ScalarAsync(Live, "select count(*) from ordering.orders"));
        Assert.Empty(await ListAsync(Live, "select nspname from pg_namespace where nspname like '%_pre_restore_%'"));
    }

    [Fact]
    public async Task Wrong_arguments_and_unknown_modules_are_refused()
    {
        Assert.Equal(2, (await RunAsync("restore-module", "--module", "ordering")).Code);
        Assert.Equal(2, (await RunAsync("restore-module", "--module", "ordering", "--from", Restored, "--rewind-consumers-to", "yesterday")).Code);
        Assert.Equal(1, (await RunAsync("restore-module", "--module", "nope", "--from", Restored)).Code);
    }

    private static Guid OrderId(int n) => Guid.Parse($"0193f0a0-0000-7000-8000-{n:D12}");

    private static Task InsertOrderAsync(string database, int n) => ExecuteAsync(database, $"""
        insert into ordering.orders (id, store_id, business_date, order_number, channel, consumption_mode, price_source, status, currency,
            subtotal, discount_total, taxable_subtotal, exempt_subtotal, tax_rate, tax_total, total, cash_rounding_increment, request_hash, created_at)
        values ('{OrderId(n)}', '{Store}', '2026-12-10', {n}, 'Counter', 'TakeAway', 'Server', 'Paid', 'USD',
            9.00, 0, 9.00, 0, 0.08875, 0.80, 9.80, 0.05, 'hash-{n}', '2026-12-10T14:0{n}:00Z');
        insert into ordering.order_lines (order_id, id, position, menu_item_id, name, size_code, quantity, unit_price, line_discount, line_total,
            modifiers, station, tax_category, taxable)
        select '{OrderId(n)}', gen_random_uuid(), p, gen_random_uuid(), 'Latte', 'M', 1, 4.50, 0, 4.50, '[]', 'Bar', 'PreparedFoodAndDrink', true
        from generate_series(1, 2) p;
        """);

    /// <summary>Runs the host's command line as the Container Apps job does, against the live database.</summary>
    private async Task<(int Code, string Output)> RunAsync(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CoffeeShop.Host.dll"));
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["ConnectionStrings__coffeeshop"] = Live;
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        start.Environment["Kafka__BootstrapServers"] = "localhost:1"; // never reached without --rewind-consumers-to
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(Ct);
        var stderr = process.StandardError.ReadToEndAsync(Ct);
        await process.WaitForExitAsync(Ct);
        return (process.ExitCode, await stdout + await stderr);
    }

    private static async Task<Dictionary<string, long>> CountsAsync(string database, string schema)
    {
        var counts = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var table in await ListAsync(database, $"select table_name from information_schema.tables where table_schema = '{schema}' and table_type = 'BASE TABLE'"))
        {
            counts[table] = await ScalarAsync(database, $"select count(*) from {schema}.\"{table}\"");
        }

        return counts;
    }

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<long> ScalarAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<List<string>> ListAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(database);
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

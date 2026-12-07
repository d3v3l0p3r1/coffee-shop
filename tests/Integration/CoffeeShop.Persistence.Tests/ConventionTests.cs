using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CoffeeShop.Persistence.Tests;

[Trait("Category", "Integration")]
public sealed class ConventionTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Columns_follow_the_data_rules()
    {
        var columns = await ColumnsAsync("alpha", "prices");

        Assert.Equal("uuid", columns["id"]);
        Assert.Equal("uuid", columns["store_id"]);
        Assert.Equal("numeric(12,2)", columns["unit_price_amount"]);
        Assert.Equal("character(3)", columns["unit_price_currency"]);
        Assert.Equal("numeric(12,2)", columns["weight"]);
        Assert.Equal("timestamp with time zone", columns["valid_from"]);
        Assert.Equal("timestamp with time zone", columns["created_at"]);
        Assert.DoesNotContain("xmin", columns.Keys); // system column, not created
    }

    [Fact]
    public async Task Same_entity_in_two_modules_gets_a_table_in_each_schema()
    {
        Assert.NotEmpty(await ColumnsAsync("alpha", "outbox_messages"));
        Assert.NotEmpty(await ColumnsAsync("beta", "outbox_messages"));

        using var services = postgres.BuildServices();
        await using var scope = services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<AlphaDbContext>().Outbox.Add(new OutboxMessage
        {
            Id = Guid.CreateVersion7(),
            Topic = "alpha-only",
            MessageKey = "k",
            Type = "coffeeshop.alpha.Test.v1",
            Payload = "{}",
            Headers = "{}",
            CreatedAt = DateTimeOffset.UtcNow,
        });
        await scope.ServiceProvider.GetRequiredService<AlphaDbContext>().SaveChangesAsync(Ct);

        Assert.True(await scope.ServiceProvider.GetRequiredService<AlphaDbContext>().Outbox.AnyAsync(m => m.Topic == "alpha-only", Ct));
        Assert.False(await scope.ServiceProvider.GetRequiredService<BetaDbContext>().Outbox.AnyAsync(m => m.Topic == "alpha-only", Ct));
    }

    [Fact]
    public async Task Raw_sql_runs_in_the_module_schema()
    {
        using var services = postgres.BuildServices();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<BetaDbContext>();

        var schema = await db.Database.SqlQuery<string>($"select current_schema() as \"Value\"").SingleAsync(Ct);

        Assert.Equal("beta", schema);
    }

    private async Task<Dictionary<string, string>> ColumnsAsync(string schema, string table)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            select a.attname, format_type(a.atttypid, a.atttypmod)
            from pg_attribute a join pg_class c on c.oid = a.attrelid join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = $1 and c.relname = $2 and a.attnum > 0 and not a.attisdropped
            """, connection);
        command.Parameters.AddWithValue(schema);
        command.Parameters.AddWithValue(table);
        var result = new Dictionary<string, string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            result[reader.GetString(0)] = reader.GetString(1);
        }

        return result;
    }
}

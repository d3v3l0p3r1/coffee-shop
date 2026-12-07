using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(CoffeeShop.Persistence.Tests.PostgresFixture))]

namespace CoffeeShop.Persistence.Tests;

/// <summary>One Postgres container for the test run. Schemas are created with EnsureCreated per test class.</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17.6").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        using var services = BuildServices();
        await using var scope = services.CreateAsyncScope();
        foreach (var db in new DbContext[] { scope.ServiceProvider.GetRequiredService<AlphaDbContext>(), scope.ServiceProvider.GetRequiredService<BetaDbContext>() })
        {
            // EnsureCreated stops after the first context in a database, so create each schema's tables explicitly.
            await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
        }
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();

    /// <summary>Services as a module registers them, with a settable store and user.</summary>
    internal ServiceProvider BuildServices(TimeProvider? clock = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:coffeeshop"] = ConnectionString });
        if (clock is not null)
        {
            builder.Services.AddSingleton(clock);
        }

        builder.AddModuleDbContext<AlphaDbContext>("alpha");
        builder.AddModuleDbContext<BetaDbContext>("beta");
        return builder.Services.BuildServiceProvider();
    }
}

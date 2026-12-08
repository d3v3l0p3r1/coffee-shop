using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace CoffeeShop.Persistence;

/// <summary>Registration of module DbContexts.</summary>
public static class PersistenceExtensions
{
    /// <summary>Name of the migrations history table inside each module schema.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Registers <typeparamref name="TContext"/> for a module: Npgsql with <c>Search Path=&lt;schema&gt;</c> (so raw SQL
    /// cannot silently hit another schema), migrations history and migrations in the module's own schema and assembly,
    /// snake_case names, the data-rules interceptor and the audit interceptor. The migration runner (<c>migrate</c>) picks it up.
    /// </summary>
    public static IHostApplicationBuilder AddModuleDbContext<TContext>(
        this IHostApplicationBuilder builder, string schema, string connectionName = "coffeeshop")
        where TContext : CoffeeShopDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(schema);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddScoped<ScopeContext>();
        builder.Services.TryAddScoped<ICurrentStore>(sp => sp.GetRequiredService<ScopeContext>());
        builder.Services.TryAddScoped<ICurrentActor>(sp => sp.GetRequiredService<ScopeContext>());
        builder.Services.TryAddSingleton<OutboxSignal>();

        var connectionString = ModuleConnectionString(builder.Configuration.GetConnectionString(connectionName), schema);
        var entraAuth = PostgresDataSources.UsesEntraAuth(builder.Configuration);
        if (connectionString.Length > 0)
        {
            // One pooled data source per module (its search path), with Entra token passwords in Azure.
            builder.Services.AddKeyedSingleton(schema, (_, _) => PostgresDataSources.Create(connectionString, entraAuth));
        }

        builder.Services.AddDbContext<TContext>((sp, options) => (connectionString.Length > 0
                ? options.UseNpgsql(sp.GetRequiredKeyedService<NpgsqlDataSource>(schema), Npgsql)
                : options.UseNpgsql(connectionString, Npgsql))
            .UseSnakeCaseNamingConvention()
            .AddInterceptors(
                new DataRulesInterceptor(sp.GetRequiredService<TimeProvider>(), sp.GetService<ICurrentActor>(), sp.GetService<ICurrentStore>()),
                new AuditInterceptor(sp.GetRequiredService<TimeProvider>(), sp.GetService<ICurrentActor>(), sp.GetService<ICurrentStore>()),
                new OutboxSignalInterceptor(sp.GetRequiredService<OutboxSignal>(), schema)));

        builder.Services.AddSingleton(new ModuleDbContext(schema, typeof(TContext)));
        return builder;

        void Npgsql(Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure.NpgsqlDbContextOptionsBuilder npgsql) => npgsql
            .MigrationsHistoryTable(MigrationsHistoryTable, schema)
            .MigrationsAssembly(typeof(TContext).Assembly.GetName().Name);
    }

    /// <summary>Adds <c>Search Path=&lt;schema&gt;</c> to the shared connection string (empty stays empty).</summary>
    public static string ModuleConnectionString(string? connectionString, string schema)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return string.Empty;
        }

        return new NpgsqlConnectionStringBuilder(connectionString) { SearchPath = schema }.ConnectionString;
    }
}

/// <summary>A module DbContext known to the migration runner.</summary>
public sealed record ModuleDbContext(string Schema, Type ContextType);

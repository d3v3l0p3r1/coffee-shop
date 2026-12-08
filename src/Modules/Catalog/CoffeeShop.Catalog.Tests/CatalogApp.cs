using System.Collections.Concurrent;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Security;
using CoffeeShop.Security.StaffTokens;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Catalog.Tests;

[CollectionDefinition(Name)]
public sealed class CatalogAppCollection : ICollectionFixture<CatalogApp>
{
    public const string Name = "catalog app";
}

/// <summary>
/// The host with only the Catalog module, as the conventions ask: real authentication with a fake Entra issuer,
/// Postgres in a container with the module's migrations applied, every log line captured. Events go to the real outbox
/// (assert them with <c>OutboxAssertions</c>); the relay is off, so Kafka is not needed. Images go to a temp folder.
/// </summary>
public sealed class CatalogApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    public WebApplication App { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public LogSink Logs { get; } = new();

    public string ImageFolder { get; } = Path.Combine(Path.GetTempPath(), $"catalog-tests-{Guid.NewGuid():N}");

    public IStaffTokenService Tokens => App.Services.GetRequiredService<IStaffTokenService>();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:coffeeshop"] = _postgres.GetConnectionString(),
            ["Kafka:OutboxRelay"] = "false",
            ["Storage:LocalPath"] = ImageFolder,
        });
        builder.Logging.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(Logs);
        builder.AddKafkaMessaging();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();
        builder.AddModules(typeof(CatalogModule));

        App = builder.Build();
        App.UseCoffeeShopAuthentication();
        App.MapModules();

        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Database.MigrateAsync();
        }

        await App.StartAsync();
        Client = App.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
        await _postgres.DisposeAsync();
        if (Directory.Exists(ImageFolder))
        {
            Directory.Delete(ImageFolder, recursive: true);
        }
    }
}

/// <summary>Captures every log message with its structured values.</summary>
public sealed class LogSink : ILoggerProvider
{
    private readonly ConcurrentQueue<string> _lines = new();

    public IReadOnlyCollection<string> Lines => _lines;

    public ILogger CreateLogger(string categoryName) => new Logger(categoryName, _lines);

    public void Dispose()
    {
    }

    private sealed class Logger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            var values = state is IEnumerable<KeyValuePair<string, object?>> pairs ? string.Join(" ", pairs.Select(p => $"{p.Key}={p.Value}")) : string.Empty;
            lines.Enqueue($"{category} {formatter(state, exception)} {values} {exception}");
        }
    }
}

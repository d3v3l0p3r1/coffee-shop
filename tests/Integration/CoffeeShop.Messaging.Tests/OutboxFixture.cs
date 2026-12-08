using CoffeeShop.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(CoffeeShop.Messaging.Tests.PostgresFixture))]

namespace CoffeeShop.Messaging.Tests;

/// <summary>One Postgres for the run with the <c>probe</c> module schema (its tables plus outbox and inbox).</summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17.6").Build();

    public string ConnectionString => _container.GetConnectionString();

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        var builder = Host.CreateEmptyApplicationBuilder(new());
        builder.Configuration.AddInMemoryCollection([new("ConnectionStrings:coffeeshop", ConnectionString)]);
        builder.AddModuleDbContext<ProbeDbContext>(ProbeDbContext.Name);
        using var services = builder.Services.BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ProbeDbContext>();
        await db.Database.ExecuteSqlRawAsync($"CREATE SCHEMA IF NOT EXISTS {ProbeDbContext.Name};");
        await db.Database.ExecuteSqlRawAsync(db.Database.GenerateCreateScript());
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}

/// <summary>A test module: consumer group and schema <c>probe</c>, so its handlers run through the inbox.</summary>
internal sealed class ProbeDbContext(DbContextOptions<ProbeDbContext> options) : CoffeeShopDbContext(options)
{
    public const string Name = "probe";

    public override string Schema => Name;

    public DbSet<Note> Notes => Set<Note>();

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
    }
}

internal sealed class Note : Entity
{
    public required string Run { get; init; }

    public int Number { get; init; }
}

/// <summary>Owned by the probe module (ce_type), so it is written to the probe outbox.</summary>
[EventType("coffeeshop.probe.NoteAdded.v1", Topic = "barista.ticket-events.v1")]
internal sealed record NoteAdded(string Run, int Number) : IntegrationEvent;

/// <summary>Not idempotent by itself: adds a note per delivery. The inbox must make it run once.</summary>
internal sealed class NoteAddedHandler(ProbeDbContext db) : IEventHandler<NoteAdded>
{
    public Task HandleAsync(NoteAdded @event, MessageContext context, CancellationToken cancellationToken)
    {
        db.Notes.Add(new Note { Run = @event.Run, Number = @event.Number });
        return Task.CompletedTask;
    }
}

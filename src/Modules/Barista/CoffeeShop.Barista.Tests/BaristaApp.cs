using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Barista.Features.Tickets;
using CoffeeShop.Messaging;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.StaffTokens;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Barista.Tests;

[CollectionDefinition(Name)]
public sealed class BaristaAppCollection : ICollectionFixture<BaristaApp>
{
    public const string Name = "barista app";
}

/// <summary>
/// The host with only the Barista module: real authentication with a fake Entra issuer, Postgres in a container, a
/// fake clock that tests never move (staff tokens are checked against real time; tests age rows instead), no Kafka
/// (consumers and relay off; events go to the outbox, handlers are driven through the inbox).
/// </summary>
public sealed class BaristaApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    public WebApplication App { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    internal IStaffTokenService Tokens => App.Services.GetRequiredService<IStaffTokenService>();

    internal TicketHousekeeping Housekeeping => App.Services.GetServices<IHostedService>().OfType<TicketHousekeeping>().Single();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:coffeeshop"] = _postgres.GetConnectionString(),
            ["Kafka:OutboxRelay"] = "false",
            ["Kafka:Consumers"] = "false",
            ["Barista:HousekeepingInterval"] = "1.00:00:00",
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.AddKafkaMessaging();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();
        builder.Services.PostConfigure<JwtBearerOptions>(CoffeeShopAuthentication.EntraScheme, o => o.TimeProvider = TimeProvider.System);
        builder.AddModules(typeof(BaristaModule));

        App = builder.Build();
        App.UseCoffeeShopAuthentication();
        App.MapModules();

        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<BaristaDbContext>().Database.MigrateAsync();
        }

        await App.StartAsync();
        Client = App.GetTestClient();
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    /// <summary>Delivers <see cref="OrderPlaced"/> to <see cref="TicketHandlers"/> twice through the inbox; the ticket must not change on the second.</summary>
    internal Task DeliverAsync(OrderPlaced @event, Guid orderId) =>
        HandlerHarness.DeliverTwiceAsync<OrderPlaced, TicketHandlers>(App.Services, BaristaModule.Name, @event, sp => SnapshotAsync(sp, orderId), ct: Ct);

    /// <summary>Delivers <see cref="OrderCancelled"/> twice through the inbox.</summary>
    internal Task DeliverAsync(OrderCancelled @event, Guid orderId) =>
        HandlerHarness.DeliverTwiceAsync<OrderCancelled, TicketHandlers>(App.Services, BaristaModule.Name, @event, sp => SnapshotAsync(sp, orderId), ct: Ct);

    private static async Task<object?> SnapshotAsync(IServiceProvider services, Guid orderId)
    {
        var ticket = await services.GetRequiredService<BaristaDbContext>().Tickets.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(t => t.OrderId == orderId, Ct);
        return ticket is null ? null : new { ticket.Status, ticket.Lines, ticket.Stations, ticket.Placed };
    }

    /// <summary>Delivers <see cref="OrderPlaced"/> for a new order of <paramref name="storeId"/> and returns it.</summary>
    internal async Task<OrderPlaced> PlaceAsync(Guid storeId, params Station[] stations)
    {
        var placed = Placed(storeId, stations.Length == 0 ? [Station.Bar] : stations);
        await DeliverAsync(placed, placed.OrderId);
        return placed;
    }

    internal static OrderPlaced Placed(Guid storeId, params Station[] stations) => new(
        Guid.CreateVersion7(), Random.Shared.Next(1, 999), OrderChannel.Counter, ConsumptionMode.ToGo, "Ann",
        [.. stations.Select((s, i) => Line(s == Station.Bar ? "Latte" : "Croissant", s, i))],
        DateTimeOffset.UtcNow, LoyaltyRedemptionId: null, PickupAt: null, CustomerId: Guid.CreateVersion7())
    { StoreId = storeId };

    internal static OrderLine Line(string name, Station station, int index = 0, Guid? comboId = null, Guid? lineId = null) => new(
        lineId ?? Guid.CreateVersion7(), Guid.CreateVersion7(), name, "M", 1 + index, 5.25m,
        [new OrderLineModifier(Guid.CreateVersion7(), "Oat milk", 0.75m, 1), new OrderLineModifier(Guid.CreateVersion7(), "Extra shot", 0.90m, 2)],
        6.00m, TaxCategory.PreparedFoodAndDrink, Taxable: true, comboId, station, Notes: "extra hot");

    /// <summary>A KDS device of <paramref name="storeId"/> with a barista switched in.</summary>
    internal Task<TestCaller> BaristaAsync(Guid storeId, Guid? staffId = null) =>
        TestCaller.Device(storeId, CoffeeShopRoles.KdsDevice).WithStaffAsync(Tokens, staffId ?? Guid.CreateVersion7(), CoffeeShopRoles.Barista, Ct);

    internal async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path)
    {
        using var request = new HttpRequestMessage(method, path);
        return await Client.SendAsync(caller.Authorize(request), Ct);
    }

    internal async Task<JsonElement> GetActiveAsync(TestCaller caller, string query = "")
    {
        using var response = await SendAsync(caller, HttpMethod.Get, TicketEndpoints.Path + query);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    internal async Task<Ticket> TicketAsync(Guid orderId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BaristaDbContext>().Tickets.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(t => t.OrderId == orderId, Ct);
    }

    /// <summary>Moves the ticket's timestamps <paramref name="by"/> into the past (instead of moving the clock).</summary>
    internal async Task AgeAsync(Guid orderId, TimeSpan by)
    {
        await using var scope = App.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<BaristaDbContext>().Tickets.IgnoreQueryFilters()
            .Where(t => t.OrderId == orderId)
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.ReceivedAt, t => t.ReceivedAt - by)
                .SetProperty(t => t.LastActionAt, t => t.LastActionAt - by)
                .SetProperty(t => t.ReadyAt, t => t.ReadyAt - by)
                .SetProperty(t => t.CancelledAt, t => t.CancelledAt - by), Ct);
    }

    /// <summary>The module's outbox (relay off: nothing is ever sent unless a test says so).</summary>
    internal async Task<IReadOnlyList<TEvent>> OutboxAsync<TEvent>(Guid orderId)
        where TEvent : IntegrationEvent
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<BaristaDbContext>().OutboxEventsAsync<TEvent>(orderId.ToString(), Ct);
    }

    internal async Task MarkSentAsync(Guid orderId)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var key = orderId.ToString();
        var now = Clock.GetUtcNow();
        await scope.ServiceProvider.GetRequiredService<BaristaDbContext>().Set<OutboxMessage>()
            .Where(m => m.MessageKey == key).ExecuteUpdateAsync(s => s.SetProperty(m => m.SentAt, now), Ct);
    }

    internal HubConnection Connect(TestCaller caller)
    {
        var server = App.GetTestServer();
        return new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, KdsHub.Path), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.AccessTokenProvider = () => Task.FromResult<string?>(TestIdentity.CreateEntraToken(caller.ObjectId, caller.Roles, caller.StoreId));
            })
            .Build();
    }
}

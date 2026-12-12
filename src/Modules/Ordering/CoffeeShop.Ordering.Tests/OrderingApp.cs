using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.StaffTokens;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Ordering.Tests;

[CollectionDefinition(Name)]
public sealed class OrderingAppCollection : ICollectionFixture<OrderingApp>
{
    public const string Name = "ordering app";
}

/// <summary>
/// The host with only the Ordering module: real authentication with a fake Entra issuer, Postgres in a container,
/// a fake clock, no Kafka (consumers and relay off; events go to the outbox, handlers are driven through the inbox).
/// The menu snapshot comes from <see cref="Snapshot"/>, so start-up runs the real bootstrap.
/// </summary>
public sealed class OrderingApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    public WebApplication App { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    /// <summary>Starts at the real time (Entra tokens are minted with it); tests move it forward.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    /// <summary>The store and menu in the snapshot topic at start-up.</summary>
    internal TestMenu SnapshotMenu { get; } = new();

    /// <summary>An item deleted in Catalog: its snapshot entry is a tombstone after its last state.</summary>
    internal Guid DeletedItemId { get; } = Guid.CreateVersion7();

    internal FakeSnapshotReader Snapshot { get; } = new();

    /// <summary>Stands in for the Loyalty module's query interface (T36): tests put redemptions in it.</summary>
    internal FakeLoyaltyQueries Loyalty { get; } = new();

    internal IStaffTokenService Tokens => App.Services.GetRequiredService<IStaffTokenService>();

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        FillSnapshot();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:coffeeshop"] = _postgres.GetConnectionString(),
            ["Kafka:OutboxRelay"] = "false",
            ["Kafka:Consumers"] = "false",
            ["Ordering:SweepInterval"] = "1.00:00:00",
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton<ISnapshotReader>(Snapshot);
        builder.Services.AddSingleton<ILoyaltyQueries>(Loyalty);
        builder.AddKafkaMessaging();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();
        builder.Services.PostConfigure<JwtBearerOptions>(CoffeeShopAuthentication.EntraScheme, o => o.TimeProvider = TimeProvider.System);
        builder.AddModules(typeof(OrderingModule));

        App = builder.Build();
        App.UseCoffeeShopAuthentication();
        App.MapModules();

        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OrderingDbContext>().Database.MigrateAsync();
        }

        await App.StartAsync();
        Client = App.GetTestClient();
        var readiness = App.Services.GetRequiredService<ReplicaReadiness>();
        for (var i = 0; i < 100 && !readiness.IsReady; i++)
        {
            await Task.Delay(100);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    /// <summary>Delivers a Catalog or other module event to an Ordering handler twice through the inbox.</summary>
    internal Task DeliverAsync<TEvent, THandler>(TEvent @event, Func<IServiceProvider, Task<object?>>? snapshot = null)
        where TEvent : IntegrationEvent
        where THandler : class, IEventHandler<TEvent> =>
        HandlerHarness.DeliverTwiceAsync<TEvent, THandler>(App.Services, OrderingModule.Name, @event, snapshot ?? (_ => Task.FromResult<object?>(null)), ct: TestContext.Current.CancellationToken);

    /// <summary>The store's settings and every item of <paramref name="menu"/> arrive over the live topic.</summary>
    internal async Task PublishMenuAsync(TestMenu menu, StoreSettingsChanged? store = null)
    {
        await DeliverAsync<StoreSettingsChanged, StoreSettingsChangedHandler>(store ?? menu.Store());
        foreach (var item in menu.Items)
        {
            await DeliverAsync<MenuItemChanged, MenuItemChangedHandler>(item);
        }
    }

    /// <summary>A POS device of <paramref name="storeId"/> with a staff member of <paramref name="role"/> switched in.</summary>
    internal Task<TestCaller> StaffAsync(Guid storeId, string role = CoffeeShopRoles.Cashier) =>
        TestCaller.Device(storeId).WithStaffAsync(Tokens, Guid.CreateVersion7(), role, TestContext.Current.CancellationToken);

    /// <summary><paramref name="caller"/> with a manager's override token for this request.</summary>
    internal async Task<TestCaller> WithOverrideAsync(TestCaller caller) => caller with
    {
        OverrideToken = (await Tokens.IssueAsync(Guid.CreateVersion7(), CoffeeShopRoles.Manager, caller.StoreId!.Value, caller.ObjectId, TestContext.Current.CancellationToken)).Token,
    };

    internal async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        return await Client.SendAsync(caller.Authorize(request), TestContext.Current.CancellationToken);
    }

    internal static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    /// <summary>A scope for <paramref name="storeId"/> (store-scoped queries see its rows).</summary>
    internal AsyncServiceScope Scope(Guid storeId)
    {
        var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = storeId;
        return scope;
    }

    private void FillSnapshot()
    {
        var menu = SnapshotMenu;
        Snapshot.Add("store:" + menu.StoreId, menu.Store());
        foreach (var item in menu.Items)
        {
            Snapshot.Add("menu:" + item.MenuItemId, item);
            Snapshot.Add("recipe:" + item.MenuItemId, new RecipeChanged(item.MenuItemId, [], [], item.Version + 1) { StoreId = menu.StoreId });
        }

        var deleted = menu.Croissant with { MenuItemId = DeletedItemId, Name = "Old muffin" };
        Snapshot.Add("menu:" + DeletedItemId, deleted);
        Snapshot.Tombstone<MenuItemChanged>("menu:" + DeletedItemId, menu.StoreId);
        Snapshot.Tombstone<RecipeChanged>("recipe:" + DeletedItemId, menu.StoreId);
    }
}

/// <summary>An in-memory compacted topic.</summary>
internal sealed class FakeSnapshotReader : ISnapshotReader
{
    private readonly List<SnapshotMessage> _messages = [];

    public int Reads { get; private set; }

    public void Add<TEvent>(string key, TEvent @event)
        where TEvent : IntegrationEvent =>
        _messages.Add(new SnapshotMessage(key, EventTypeRegistry.Describe(typeof(TEvent)).Type, @event.StoreId, JsonSerializer.Serialize(@event, EventSerialization.Options)));

    public void Tombstone<TEvent>(string key, Guid storeId)
        where TEvent : IntegrationEvent =>
        _messages.Add(new SnapshotMessage(key, EventTypeRegistry.Describe(typeof(TEvent)).Type, storeId, null));

    public async Task<int> ReadAsync(string topic, Func<SnapshotMessage, CancellationToken, Task> apply, CancellationToken cancellationToken)
    {
        Reads++;
        foreach (var message in _messages)
        {
            await apply(message, cancellationToken);
        }

        return _messages.Count;
    }
}

/// <summary>An in-memory <see cref="ILoyaltyQueries"/>: the redemptions a test adds.</summary>
internal sealed class FakeLoyaltyQueries : ILoyaltyQueries
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, RedemptionDto> _redemptions = new();

    public RedemptionDto Add(RedemptionDto redemption) => _redemptions[redemption.Id] = redemption;

    public Task<RedemptionDto?> GetRedemptionAsync(Guid redemptionId, CancellationToken cancellationToken) =>
        Task.FromResult(_redemptions.GetValueOrDefault(redemptionId));

    public Task<ContactDto?> GetCustomerContactAsync(Guid customerId, CancellationToken cancellationToken) => Task.FromResult<ContactDto?>(null);

    public Task<ContactDto?> GetGuestContactAsync(Guid orderId, CancellationToken cancellationToken) => Task.FromResult<ContactDto?>(null);
}

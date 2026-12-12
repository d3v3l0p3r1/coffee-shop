using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Loyalty.Features.Points;
using CoffeeShop.Messaging;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Loyalty.Tests;

[CollectionDefinition(Name)]
public sealed class LoyaltyAppCollection : ICollectionFixture<LoyaltyApp>
{
    public const string Name = "loyalty app";
}

/// <summary>
/// The host with only the Loyalty module (switched on): fake staff and customer issuers, Postgres in a container, a
/// fake clock tests never move (they age rows instead), no Kafka (handlers are driven through the inbox).
/// </summary>
public sealed class LoyaltyApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    public WebApplication App { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    internal LoyaltyHousekeeping Housekeeping => App.Services.GetServices<IHostedService>().OfType<LoyaltyHousekeeping>().Single();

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
            ["Modules:Loyalty:Enabled"] = "true",
            ["Modules:Loyalty:HousekeepingInterval"] = "1.00:00:00",
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.AddKafkaMessaging();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();
        builder.AddModules(typeof(LoyaltyModule));

        App = builder.Build();
        App.UseCoffeeShopAuthentication();
        App.MapModules();

        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<LoyaltyDbContext>().Database.MigrateAsync();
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

    internal async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return await Client.SendAsync(caller.Authorize(request), Ct);
    }

    internal async Task<JsonElement> JsonAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var response = await SendAsync(caller, method, path, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>A signed-in customer with a profile; returns the caller and the customer id.</summary>
    internal async Task<(TestCaller Caller, Guid CustomerId, string CardCode)> SignUpAsync(string? phone = null, string firstName = "Dana")
    {
        var caller = TestCaller.Customer();
        var profile = await JsonAsync(caller, HttpMethod.Put, "/api/loyalty/me", new
        {
            firstName,
            email = $"{caller.ObjectId:N}@example.test",
            phone = phone ?? RandomPhone(),
            marketingConsent = false,
            acceptedTermsVersion = "2026-12",
        });
        return (caller, profile.GetProperty("customerId").GetGuid(), profile.GetProperty("cardCode").GetString()!);
    }

    internal static string RandomPhone() => $"+1212{Random.Shared.Next(2_000_000, 9_999_999)}";

    /// <summary>Delivers an event to <see cref="PointsHandlers"/> twice through the inbox; nothing may change on the second.</summary>
    internal Task DeliverAsync(OrderCompleted @event, Guid customerId) =>
        HandlerHarness.DeliverTwiceAsync<OrderCompleted, PointsHandlers>(App.Services, LoyaltyModule.Name, @event, sp => SnapshotAsync(sp, customerId), ct: Ct);

    internal Task DeliverAsync(RefundIssued @event, Guid customerId) =>
        HandlerHarness.DeliverTwiceAsync<RefundIssued, PointsHandlers>(App.Services, LoyaltyModule.Name, @event, sp => SnapshotAsync(sp, customerId), ct: Ct);

    internal Task DeliverAsync(OrderCreated @event, Guid customerId) =>
        HandlerHarness.DeliverTwiceAsync<OrderCreated, PointsHandlers>(App.Services, LoyaltyModule.Name, @event, sp => SnapshotAsync(sp, customerId), ct: Ct);

    internal Task DeliverAsync(OrderPlaced @event, Guid customerId) =>
        HandlerHarness.DeliverTwiceAsync<OrderPlaced, PointsHandlers>(App.Services, LoyaltyModule.Name, @event, sp => SnapshotAsync(sp, customerId), ct: Ct);

    internal Task DeliverAsync(OrderCancelled @event, Guid customerId) =>
        HandlerHarness.DeliverTwiceAsync<OrderCancelled, PointsHandlers>(App.Services, LoyaltyModule.Name, @event, sp => SnapshotAsync(sp, customerId), ct: Ct);

    private static async Task<object?> SnapshotAsync(IServiceProvider services, Guid customerId)
    {
        var db = services.GetRequiredService<LoyaltyDbContext>();
        var balance = await db.Balances.AsNoTracking().Where(b => b.CustomerId == customerId).Select(b => b.Points).SingleOrDefaultAsync(Ct);
        var entries = await db.PointsEntries.AsNoTracking().CountAsync(e => e.CustomerId == customerId, Ct);
        var redemptions = await db.Redemptions.AsNoTracking().Where(r => r.CustomerId == customerId)
            .OrderBy(r => r.Id).Select(r => new { r.Status, r.OrderId }).ToListAsync(Ct);
        var outbox = await db.Set<OutboxMessage>().AsNoTracking().CountAsync(Ct);
        return new { balance, entries, redemptions, outbox };
    }

    internal static OrderCompleted Completed(Guid storeId, Guid? customerId, params decimal[] lineTotals) => new(
        Guid.CreateVersion7(), OrderChannel.Counter, customerId, [.. lineTotals.Select(t => Line(t))], lineTotals.Sum() * 1.08875m, "USD", DateTimeOffset.UtcNow)
    { StoreId = storeId };

    internal static RefundIssued Refund(OrderCompleted order, decimal amount, decimal tax) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), order.OrderId, order.CustomerId, amount, tax, Lines: null, "Spilled", PaymentMethod.Card, Guid.CreateVersion7())
    { StoreId = order.StoreId };

    internal static OrderLine Line(decimal total, Guid? menuItemId = null) => new(
        Guid.CreateVersion7(), menuItemId ?? Guid.CreateVersion7(), "Latte", "M", 1, total, [], total,
        TaxCategory.PreparedFoodAndDrink, Taxable: true, ComboId: null, Station.Bar, Notes: null);

    internal static OrderCreated Created(Guid storeId, Guid orderId, Guid customerId, Guid redemptionId) => new(
        orderId, 7, OrderChannel.Counter, ConsumptionMode.ToGo, customerId, [Line(0m)], 5m, 5m, 0m, 0m, 0.08875m, 0m, 0m, "USD",
        CreatedByStaffId: null, LoyaltyRedemptionId: redemptionId)
    { StoreId = storeId };

    internal static OrderPlaced Placed(Guid storeId, Guid orderId, Guid customerId, Guid redemptionId) => new(
        orderId, 7, OrderChannel.Counter, ConsumptionMode.ToGo, null, [Line(0m)], DateTimeOffset.UtcNow, redemptionId, PickupAt: null, customerId)
    { StoreId = storeId };

    /// <summary>Earns <paramref name="points"/> for the customer through a completed order.</summary>
    internal async Task EarnAsync(Guid storeId, Guid customerId, int points) =>
        await DeliverAsync(Completed(storeId, customerId, points), customerId);

    /// <summary>A reward of <paramref name="storeId"/>, created by a manager through the API.</summary>
    internal async Task<Guid> RewardAsync(Guid storeId, int cost, decimal amount = 3m)
    {
        var manager = TestCaller.User(CoffeeShopRoles.Manager, storeId);
        var reward = await JsonAsync(manager, HttpMethod.Post, "/api/loyalty/admin/rewards", new
        {
            name = $"${amount} off",
            pointsCost = cost,
            discountType = "Amount",
            discountValue = amount,
        });
        return reward.GetProperty("id").GetGuid();
    }

    internal async Task<T> WithDbAsync<T>(Func<LoyaltyDbContext, Task<T>> action)
    {
        await using var scope = App.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<LoyaltyDbContext>());
    }

    internal async Task<IReadOnlyList<TEvent>> OutboxAsync<TEvent>(Guid customerId)
        where TEvent : IntegrationEvent =>
        await WithDbAsync(db => db.OutboxEventsAsync<TEvent>(customerId.ToString(), Ct));
}

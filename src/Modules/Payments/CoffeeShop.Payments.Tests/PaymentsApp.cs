using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.StaffTokens;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Payments.Tests;

[CollectionDefinition(Name)]
public sealed class PaymentsAppCollection : ICollectionFixture<PaymentsApp>
{
    public const string Name = "payments app";
}

/// <summary>
/// The host with only the Payments module: real authentication with a fake Entra issuer, Postgres in a container, a
/// fake clock, no Kafka (events go to the outbox; Ordering's events are driven through the inbox), the fake PSP with an
/// immediate tap whose webhooks reach this host in memory. Every log line is kept in <see cref="Logs"/>.
/// </summary>
public sealed class PaymentsApp : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();

    public WebApplication App { get; private set; } = null!;

    public HttpClient Client { get; private set; } = null!;

    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public ConcurrentQueue<string> Logs { get; } = new();

    internal FakePaymentProvider Psp => App.Services.GetRequiredService<FakePaymentProvider>();

    internal CardPaymentMonitor Monitor => App.Services.GetRequiredService<CardPaymentMonitor>();

    internal InMemoryReceiptEmailSender Emails => App.Services.GetRequiredService<InMemoryReceiptEmailSender>();

    internal ReceiptPdfWorker PdfWorker => App.Services.GetRequiredService<ReceiptPdfWorker>();

    /// <summary>Staff names Catalog would answer (receipts show the cashier's first name).</summary>
    internal FakeCatalogQueries Catalog { get; } = new();

    internal IStaffTokenService Tokens => App.Services.GetRequiredService<IStaffTokenService>();

    /// <summary>Collects one counter of the host's <c>CoffeeShop.Payments</c> meter from now on (T31).</summary>
    internal MetricCollector<long> Metric(string name) =>
        new(App.Services.GetRequiredService<IMeterFactory>(), PaymentsMetrics.MeterName, name);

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
            ["Payments:MonitorInterval"] = "1.00:00:00",
            ["Payments:ReceiptPdfInterval"] = "1.00:00:00",
            ["Storage:ReceiptsPath"] = Path.Combine(Path.GetTempPath(), $"coffeeshop-receipts-{Guid.CreateVersion7():N}"),
            ["Psp:Provider"] = "Fake",
            ["Psp:Fake:TapDelay"] = "00:00:00.300",
            ["Psp:Fake:WebhookSecret"] = "test-secret",
        });
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Debug);
        builder.Logging.AddProvider(new ListLoggerProvider(Logs));
        builder.Services.AddSingleton<TimeProvider>(Clock);
        builder.Services.AddSingleton<ICatalogQueries>(Catalog);
        builder.AddKafkaMessaging();
        builder.AddCoffeeShopAuthentication();
        builder.Services.UseFakeEntra();
        builder.Services.PostConfigure<JwtBearerOptions>(CoffeeShopAuthentication.EntraScheme, o => o.TimeProvider = TimeProvider.System);
        builder.AddModules(typeof(PaymentsModule));
        builder.Services.AddCors(); // the webhook route carries DisableCors metadata, as in the host
        builder.Services.AddHttpClient(FakePaymentProvider.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(sp => ((TestServer)sp.GetRequiredService<IServer>()).CreateHandler());

        App = builder.Build();
        App.UseCors();
        App.UseCoffeeShopAuthentication();
        App.MapModules();
        await using (var scope = App.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.MigrateAsync();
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

    /// <summary>A POS device of <paramref name="storeId"/> with a cashier signed in.</summary>
    internal Task<TestCaller> CashierAsync(Guid storeId) =>
        TestCaller.Device(storeId).WithStaffAsync(Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, TestContext.Current.CancellationToken);

    /// <summary>Ordering's <c>OrderCreated</c> for a new order of <paramref name="total"/>, delivered twice through the inbox.</summary>
    internal async Task<Guid> OrderAsync(Guid storeId, decimal total)
    {
        var orderId = Guid.CreateVersion7();
        var tax = decimal.Round(total * 0.08875m / 1.08875m, 2);
        await DeliverAsync<OrderCreated, OrderEventHandlers>(new OrderCreated(
            orderId, 7, OrderChannel.Counter, ConsumptionMode.ToGo, CustomerId: null,
            [new OrderLine(Guid.CreateVersion7(), Guid.CreateVersion7(), "Latte", "M", 1, total - tax, [], total - tax, TaxCategory.PreparedFoodAndDrink, Taxable: true, ComboId: null, Station.Bar, Notes: null)],
            Subtotal: total - tax, DiscountTotal: 0, TaxableSubtotal: total - tax, ExemptSubtotal: 0, TaxRate: 0.08875m, TaxTotal: tax, Total: total,
            "USD", CreatedByStaffId: null, LoyaltyRedemptionId: null)
        { StoreId = storeId, OccurredAt = Clock.GetUtcNow() });
        return orderId;
    }

    /// <summary><c>OrderCreated</c> for an order of these lines, taxed like Ordering does (half up, taxable lines only).</summary>
    internal async Task<Guid> OrderAsync(Guid storeId, IReadOnlyList<OrderLine> lines, Guid? customerId = null)
    {
        var orderId = Guid.CreateVersion7();
        var taxable = lines.Where(l => l.Taxable).Sum(l => l.LineTotal);
        var exempt = lines.Where(l => !l.Taxable).Sum(l => l.LineTotal);
        var tax = decimal.Round(taxable * 0.08875m, 2, MidpointRounding.AwayFromZero);
        await DeliverAsync<OrderCreated, OrderEventHandlers>(new OrderCreated(
            orderId, 8, OrderChannel.Counter, ConsumptionMode.ToGo, customerId, lines, taxable + exempt, 0, taxable, exempt, 0.08875m, tax,
            taxable + exempt + tax, "USD", CreatedByStaffId: null, LoyaltyRedemptionId: null)
        { StoreId = storeId, OccurredAt = Clock.GetUtcNow() });
        return orderId;
    }

    internal Task DeliverAsync<TEvent, THandler>(TEvent @event)
        where TEvent : IntegrationEvent
        where THandler : class, IEventHandler<TEvent> =>
        HandlerHarness.DeliverTwiceAsync<TEvent, THandler>(App.Services, PaymentsModule.Name, @event, _ => Task.FromResult<object?>(null), ct: TestContext.Current.CancellationToken);

    /// <summary>A registered, active reader of <paramref name="storeId"/> (added as a manager).</summary>
    internal async Task<Guid> TerminalAsync(Guid storeId, Guid? pairedDeviceId = null)
    {
        var manager = TestCaller.User(CoffeeShopRoles.Manager, storeId);
        using var response = await SendAsync(manager, HttpMethod.Post, "/api/payments/terminals",
            new { pspReaderId = $"tmr_test_{Guid.CreateVersion7():N}", label = "Counter", pairedDeviceId });
        response.EnsureSuccessStatusCode();
        return (await ReadAsync(response)).GetProperty("id").GetGuid();
    }

    internal async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        return await Client.SendAsync(caller.Authorize(request), TestContext.Current.CancellationToken);
    }

    internal static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);

    /// <summary>A scope for <paramref name="storeId"/>.</summary>
    internal AsyncServiceScope Scope(Guid storeId)
    {
        var scope = App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = storeId;
        return scope;
    }

    /// <summary>The payment as stored, once <paramref name="until"/> holds (webhooks arrive in the background).</summary>
    internal async Task<Payment> PaymentAsync(Guid storeId, Guid paymentId, Func<Payment, bool>? until = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using (var scope = Scope(storeId))
            {
                var payment = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Payments.AsNoTracking()
                    .SingleAsync(p => p.Id == paymentId, TestContext.Current.CancellationToken);
                if (until is null || until(payment) || DateTime.UtcNow > deadline)
                {
                    return payment;
                }
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}

/// <summary>Keeps every formatted log line (with exception text) for the card-data check.</summary>
internal sealed class ListLoggerProvider(ConcurrentQueue<string> lines) : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, lines);

    public void Dispose()
    {
    }

    private sealed class ListLogger(string category, ConcurrentQueue<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            lines.Enqueue($"{logLevel} {category}: {formatter(state, exception)} {exception}");
    }
}

/// <summary>Only the staff roster, from <see cref="Names"/>.</summary>
internal sealed class FakeCatalogQueries : ICatalogQueries
{
    public ConcurrentDictionary<Guid, string> Names { get; } = new();

    public Task<MenuDto> GetMenuAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<StoreDto?> GetCurrentStoreAsync(CancellationToken cancellationToken) => Task.FromResult<StoreDto?>(null);

    public Task<IReadOnlyList<StaffRosterEntryDto>> GetStaffRosterAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StaffRosterEntryDto>>([.. Names.Select(n => new StaffRosterEntryDto(n.Key, n.Value, CoffeeShopRoles.Cashier))]);
}

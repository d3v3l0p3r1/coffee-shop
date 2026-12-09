using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Catalog.Features.Stores;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Catalog.Tests;

/// <summary>Store settings and sales tax configuration end to end (T17).</summary>
[Trait("Category", "Integration")]
[Collection(CatalogAppCollection.Name)]
public sealed class StoreApiTests(CatalogApp catalog)
{
    private const string Stores = "/api/catalog/stores";
    private readonly Guid _store = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(-12)); // safely today or earlier in New York's business day

    private TestCaller Owner => field ??= TestCaller.User(CoffeeShopRoles.Owner, _store);

    [Fact]
    public async Task The_seed_creates_the_manhattan_store_once_and_its_devices_read_it()
    {
        var seed = catalog.App.Services.GetServices<IModuleDataSeed>().Single(s => s.Schema == CatalogModule.Name);
        for (var run = 0; run < 2; run++)
        {
            await using var scope = catalog.App.Services.CreateAsyncScope();
            await seed.SeedAsync(scope.ServiceProvider, Ct);
        }

        var store = await GetAsync(TestCaller.Device(SeedStoreOptions.ManhattanStoreId), $"{Stores}/current");

        Assert.Equal(("America/New_York", "USD", "NY-NYC"), (store.GetProperty("timeZone").GetString(), store.GetProperty("currency").GetString(), store.GetProperty("taxJurisdiction").GetString()));
        Assert.Equal(0.08875m, store.GetProperty("currentTaxRate").GetProperty("rate").GetDecimal());
        Assert.Equal((0.05m, 100.00m, "04:00:00"), (store.GetProperty("cashRoundingIncrement").GetDecimal(), store.GetProperty("cashMaxBill").GetDecimal(), store.GetProperty("businessDayStartsAt").GetString()));
        var rules = store.GetProperty("taxRules").EnumerateArray().ToDictionary(r => $"{r.GetProperty("taxCategory").GetString()}/{r.GetProperty("consumptionMode").GetString()}", r => r.GetProperty("taxable").GetBoolean());
        Assert.Equal(8, rules.Count);
        Assert.False(rules["PackagedGroceryFood/ToGo"]);
        Assert.True(rules["PackagedGroceryFood/DineIn"]);
        Assert.False(rules["NotTaxable/DineIn"]);
        Assert.True(rules["PreparedFoodAndDrink/ToGo"]);

        await using var check = catalog.App.Services.CreateAsyncScope();
        var db = check.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var published = await db.ShouldHavePublishedAsync<StoreSettingsChanged>(SeedStoreOptions.ManhattanStoreId.ToString(), Ct);
        Assert.Equal(1, published.Version);
        Assert.Equal([new TaxRate(0.08875m, new DateOnly(2026, 1, 1))], published.TaxRates);
    }

    [Fact]
    public async Task A_future_rate_leaves_todays_rate_and_past_rates_cannot_change()
    {
        await CreateStoreAsync();
        var nextMonth = Today.AddMonths(1);

        await SendOkAsync(HttpMethod.Post, $"{Stores}/{_store}/tax-rates", new { rate = 0.09m, effectiveFrom = nextMonth });
        var store = await GetAsync(TestCaller.Device(_store), $"{Stores}/current");
        using var editPast = await SendAsync(Owner, HttpMethod.Post, $"{Stores}/{_store}/tax-rates", new { rate = 0.07m, effectiveFrom = Today.AddYears(-1) });
        using var editToday = await SendAsync(Owner, HttpMethod.Post, $"{Stores}/{_store}/tax-rates", new { rate = 0.07m, effectiveFrom = Today });
        using var deletePast = await SendAsync(Owner, HttpMethod.Delete, $"{Stores}/{_store}/tax-rates/{Today.AddYears(-1):yyyy-MM-dd}");
        using var deleteFuture = await SendAsync(Owner, HttpMethod.Delete, $"{Stores}/{_store}/tax-rates/{nextMonth:yyyy-MM-dd}");

        Assert.Equal(0.08875m, store.GetProperty("currentTaxRate").GetProperty("rate").GetDecimal());
        Assert.Equal([0.08875m, 0.09m], store.GetProperty("taxRates").EnumerateArray().Select(r => r.GetProperty("rate").GetDecimal()));
        Assert.Equal(HttpStatusCode.Conflict, editPast.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, editToday.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deletePast.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deleteFuture.StatusCode);

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var events = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().OutboxEventsAsync<StoreSettingsChanged>(_store.ToString(), Ct);
        Assert.Equal([1L, 2, 3], events.Select(e => e.Version));
        Assert.Equal([new TaxRate(0.08875m, Today.AddYears(-1)), new TaxRate(0.09m, nextMonth)], events[1].TaxRates);
        Assert.Single(events[2].TaxRates);
    }

    [Fact]
    public async Task The_rule_table_must_be_the_complete_matrix()
    {
        await CreateStoreAsync();
        var complete = Rules(packagedToGoTaxable: true);

        using var missing = await SendAsync(Owner, HttpMethod.Put, $"{Stores}/{_store}/tax-rules", new { rules = complete.Skip(1).ToArray() });
        using var duplicate = await SendAsync(Owner, HttpMethod.Put, $"{Stores}/{_store}/tax-rules", new { rules = complete.Append(complete[0]).ToArray() });
        using var unknown = await SendAsync(Owner, HttpMethod.Put, $"{Stores}/{_store}/tax-rules", new { rules = new[] { new { taxCategory = "Coffee", consumptionMode = "ToGo", taxable = true } } });
        await SendOkAsync(HttpMethod.Put, $"{Stores}/{_store}/tax-rules", new { rules = complete });
        await SendOkAsync(HttpMethod.Put, $"{Stores}/{_store}/tax-rules", new { rules = complete }); // unchanged: no event

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Contains("PreparedFoodAndDrink/DineIn", await missing.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);
        await using var scope = catalog.App.Services.CreateAsyncScope();
        var events = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().OutboxEventsAsync<StoreSettingsChanged>(_store.ToString(), Ct);
        Assert.Equal(2, events.Count);
        Assert.Contains(new TaxRule(TaxCategory.PackagedGroceryFood, ConsumptionMode.ToGo, true), events[1].TaxRules);
    }

    [Fact]
    public async Task Settings_changes_are_validated_published_audited_and_snapshotted()
    {
        await CreateStoreAsync();
        var invalid = await SendJsonAsync(HttpMethod.Put, $"{Stores}/{_store}", DefaultStore() with
        {
            TimeZone = "Mars/Olympus",
            Currency = "usd",
            CashRoundingIncrement = 2m,
            CashMaxBill = 0m,
            State = "New York",
            OpeningHours = [new OpeningHoursBody("Monday", "19:00", "07:00"), new OpeningHoursBody("Funday", "07:00", "19:00")],
        }, HttpStatusCode.BadRequest);
        var updated = await SendJsonAsync(HttpMethod.Put, $"{Stores}/{_store}", DefaultStore() with
        {
            CertificateOfAuthority = "12-3456789",
            ReceiptFooter = "Thank you!",
            OpeningHours = [new OpeningHoursBody("Monday", "07:00", "19:00")],
        }, HttpStatusCode.OK);
        await SendOkAsync(HttpMethod.Put, $"{Stores}/{_store}", DefaultStore() with
        {
            CertificateOfAuthority = "12-3456789",
            ReceiptFooter = "Thank you!",
            OpeningHours = [new OpeningHoursBody("Monday", "07:00", "19:00")],
        }); // the same again: no change, no event

        Assert.Equal(
            ["cashMaxBill", "cashRoundingIncrement", "currency", "openingHours[0].closes", "openingHours[1].day", "state", "timeZone"],
            invalid.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal("12-3456789", updated.GetProperty("certificateOfAuthority").GetString());
        Assert.Equal("Monday", updated.GetProperty("openingHours")[0].GetProperty("day").GetString());

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var events = await db.OutboxEventsAsync<StoreSettingsChanged>(_store.ToString(), Ct);
        Assert.Equal([1L, 2], events.Select(e => e.Version));
        Assert.Equal(("12-3456789", "Thank you!"), (events[1].CertificateOfAuthority, events[1].ReceiptFooter));
        var snapshot = (await db.SnapshotRowsAsync(CatalogTopics.MenuSnapshot, Ct)).Last(r => r.Key == $"store:{_store}");
        Assert.Equal(2, snapshot.As<StoreSettingsChanged>()!.Version);
        var audit = await db.Set<AuditLogEntry>().AsNoTracking().Where(a => a.Entity == "Store" && a.EntityId == _store.ToString()).ToListAsync(Ct);
        Assert.Equal(["create", "update"], audit.OrderBy(a => a.At).Select(a => a.Action));
        Assert.Equal(Owner.ObjectId.ToString(), audit[1].ActorId);
    }

    [Fact]
    public async Task Only_owners_and_admins_manage_stores_and_the_pos_bootstrap_shows_the_store()
    {
        await CreateStoreAsync();
        var manager = TestCaller.User(CoffeeShopRoles.Manager, _store);

        using var asManager = await SendAsync(manager, HttpMethod.Put, $"{Stores}/{_store}", DefaultStore());
        var current = await GetAsync(manager, $"{Stores}/current");
        using var unknown = await SendAsync(TestCaller.Device(Guid.CreateVersion7()), HttpMethod.Get, $"{Stores}/current");
        var admin = await GetAsync(TestCaller.User(CoffeeShopRoles.Admin, null), Stores);

        Assert.Equal(HttpStatusCode.Forbidden, asManager.StatusCode);
        Assert.Equal("Test shop", current.GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Contains(admin.EnumerateArray(), s => s.GetProperty("id").GetGuid() == _store);

        await using var scope = catalog.App.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ScopeContext>().StoreId = _store;
        var dto = await scope.ServiceProvider.GetRequiredService<Contracts.ICatalogQueries>().GetCurrentStoreAsync(Ct);
        Assert.Equal(new Contracts.StoreDto(_store, "Test shop", "America/New_York", "USD", 0.05m, 100.00m), dto);
    }

    private sealed record OpeningHoursBody(string Day, string Opens, string Closes);

    private sealed record StoreBody(
        Guid? Id, string Name, string? State, string TimeZone, string Currency, string TaxJurisdiction, string? CertificateOfAuthority,
        string? ReceiptFooter, decimal CashMaxBill, decimal CashRoundingIncrement, string BusinessDayStartsAt, OpeningHoursBody[]? OpeningHours);

    private static StoreBody DefaultStore() => new(null, "Test shop", "NY", "America/New_York", "USD", "NY-NYC", null, null, 100m, 0.05m, "04:00", null);

    private static object[] Rules(bool packagedToGoTaxable) =>
    [
        .. Enum.GetValues<TaxCategory>().SelectMany(c => Enum.GetValues<ConsumptionMode>().Select(m => new
        {
            taxCategory = c.ToString(),
            consumptionMode = m.ToString(),
            taxable = c != TaxCategory.NotTaxable && (c != TaxCategory.PackagedGroceryFood || m != ConsumptionMode.ToGo || packagedToGoTaxable),
        })),
    ];

    /// <summary>A store with the NYC rate from a year ago and the default rule table.</summary>
    private async Task CreateStoreAsync()
    {
        await SendJsonAsync(HttpMethod.Post, Stores, DefaultStore() with { Id = _store }, HttpStatusCode.Created);
        await using var scope = catalog.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        db.Set<StoreTaxRate>().Add(new StoreTaxRate { StoreId = _store, Rate = 0.08875m, EffectiveFrom = Today.AddYears(-1) });
        await db.SaveChangesAsync(Ct);
    }

    private async Task<JsonElement> GetAsync(TestCaller caller, string path)
    {
        using var response = await SendAsync(caller, HttpMethod.Get, path);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private async Task SendOkAsync(HttpMethod method, string path, object body)
    {
        using var response = await SendAsync(Owner, method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private async Task<JsonElement> SendJsonAsync(HttpMethod method, string path, object body, HttpStatusCode expected)
    {
        using var response = await SendAsync(Owner, method, path, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(expected == response.StatusCode, $"{method} {path}: expected {expected}, got {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var request = caller.Authorize(new HttpRequestMessage(method, path));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        return await catalog.Client.SendAsync(request, Ct);
    }
}

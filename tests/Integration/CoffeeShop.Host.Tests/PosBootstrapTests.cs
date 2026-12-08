using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

namespace CoffeeShop.Host.Tests;

/// <summary><c>GET /bff/pos/bootstrap</c> against a real database (T15 acceptance 5, the parts that hold locally).</summary>
[Trait("Category", "Integration")]
public sealed class PosBootstrapTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17.6").Build();
    private readonly Guid _store = Guid.CreateVersion7();
    private WebApplicationFactory<Program> _host = null!;
    private HttpClient _client = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        await _postgres.StartAsync();
        _host = TestHosts.Create(("ConnectionStrings:coffeeshop", _postgres.GetConnectionString()));
        _client = _host.CreateClient();
        Assert.Equal(0, await MigrationRunner.MigrateAsync(_host.Services, NullLogger.Instance, "catalog", Ct));
    }

    public async ValueTask DisposeAsync()
    {
        _client.Dispose();
        await _host.DisposeAsync();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Device_gets_menu_roster_and_server_time_and_304_while_nothing_changed()
    {
        var manager = TestCaller.User(CoffeeShopRoles.Manager, _store);
        var device = TestCaller.Device(_store);
        await SendAsync(TestCaller.User(CoffeeShopRoles.Owner, _store), HttpMethod.Post, "/api/catalog/stores", new
        {
            id = _store,
            name = "Manhattan",
            timeZone = "America/New_York",
            currency = "USD",
            taxJurisdiction = "NY-NYC",
            cashMaxBill = 100m,
            cashRoundingIncrement = 0.05m,
            businessDayStartsAt = "04:00",
        });
        var categoryId = Guid.CreateVersion7();
        await SendAsync(manager, HttpMethod.Post, "/api/catalog/admin/categories", new { id = categoryId, name = "Coffee" });
        await SendAsync(manager, HttpMethod.Post, "/api/catalog/admin/items", new
        {
            categoryId,
            name = "Latte",
            taxCategory = "PreparedFoodAndDrink",
            sizes = new[] { new { sizeCode = "M", name = "Medium", price = 4.50m } },
        });
        await SendAsync(manager, HttpMethod.Post, "/api/catalog/staff", new { displayName = "Ana K.", role = CoffeeShopRoles.Cashier, pin = "4821" });

        using var first = await _client.GetAsync("/bff/pos/bootstrap", device);
        var body = await first.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var etag = first.Headers.ETag!;

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Latte", body.GetProperty("menu").GetProperty("categories")[0].GetProperty("items")[0].GetProperty("name").GetString());
        Assert.Equal("Ana K.", body.GetProperty("roster").EnumerateArray().Single().GetProperty("displayName").GetString());
        Assert.Equal(("Manhattan", "America/New_York", "USD"), (body.GetProperty("store").GetProperty("name").GetString(), body.GetProperty("store").GetProperty("timeZone").GetString(), body.GetProperty("store").GetProperty("currency").GetString()));
        Assert.True(body.GetProperty("serverTime").GetDateTimeOffset() > DateTimeOffset.UtcNow.AddMinutes(-1));

        using var unchanged = new HttpRequestMessage(HttpMethod.Get, "/bff/pos/bootstrap");
        unchanged.Headers.IfNoneMatch.Add(etag);
        using var notModified = await _client.SendAsync(unchanged, device);
        Assert.Equal(HttpStatusCode.NotModified, notModified.StatusCode);

        await SendAsync(manager, HttpMethod.Post, "/api/catalog/staff", new { displayName = "Ben L.", role = CoffeeShopRoles.Barista, pin = "1357" });
        using var changed = new HttpRequestMessage(HttpMethod.Get, "/bff/pos/bootstrap");
        changed.Headers.IfNoneMatch.Add(etag);
        using var updated = await _client.SendAsync(changed, device);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.NotEqual(etag, updated.Headers.ETag);
    }

    [Fact]
    public async Task Only_devices_may_bootstrap()
    {
        using var manager = await _client.GetAsync("/bff/pos/bootstrap", TestCaller.User(CoffeeShopRoles.Manager, _store));
        using var anonymous = await _client.GetAsync("/bff/pos/bootstrap", caller: null);

        Assert.Equal(HttpStatusCode.Forbidden, manager.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    private async Task SendAsync(TestCaller caller, HttpMethod method, string path, object body)
    {
        using var response = await _client.SendAsync(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) }, caller);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode}");
    }
}

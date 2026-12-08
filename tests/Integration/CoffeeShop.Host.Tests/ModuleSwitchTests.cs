using System.Net;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Host.Tests;

public sealed class ModuleSwitchTests
{
    [Fact]
    public void Disabled_module_has_no_endpoints_and_no_consumers()
    {
        using var all = Start();
        using var withoutOrdering = Start(("Modules:Ordering:Enabled", "false"));

        Assert.Contains(Routes(all), r => r.StartsWith("/api/ordering", StringComparison.Ordinal));
        Assert.DoesNotContain(Routes(withoutOrdering), r => r.StartsWith("/api/ordering", StringComparison.Ordinal));

        Assert.Contains("ordering", ConsumerGroups(all));
        Assert.DoesNotContain("ordering", ConsumerGroups(withoutOrdering));
        Assert.Contains("payments", ConsumerGroups(withoutOrdering));
        Assert.DoesNotContain(withoutOrdering.Services.GetRequiredService<ModuleCatalog>().Enabled, m => m.Name == "ordering");
    }

    [Fact]
    public async Task Enabled_modules_answer_the_deployment_ping_anonymously_and_disabled_ones_do_not()
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();
        var ct = TestContext.Current.CancellationToken;

        using var ordering = await client.GetAsync("/api/ordering/_ping", caller: null);
        using var loyalty = await client.GetAsync("/api/loyalty/_ping", TestCaller.User(CoffeeShopRoles.Admin, storeId: null));

        Assert.Equal(HttpStatusCode.OK, ordering.StatusCode);
        Assert.Contains("\"ordering\"", await ordering.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, loyalty.StatusCode);
    }

    [Fact]
    public void Loyalty_and_notifications_are_off_by_default()
    {
        using var host = Start();

        var enabled = host.Services.GetRequiredService<ModuleCatalog>().Enabled.Select(m => m.Name);

        Assert.Equal(["catalog", "ordering", "payments", "barista", "inventory"], enabled);
    }

    [Fact]
    public void Disabling_a_module_whose_query_interface_is_needed_fails_at_startup()
    {
        // No module needs a query interface since Ordering keeps its own menu copy (T18), so a test module asks for one.
        var builder = Microsoft.AspNetCore.Builder.WebApplication.CreateBuilder();
        builder.Configuration["Modules:Catalog:Enabled"] = "false";

        var ex = Assert.ThrowsAny<Exception>(() => builder.AddModules(typeof(Catalog.CatalogModule), typeof(NeedsCatalogModule)));

        Assert.Contains("ICatalogQueries", ex.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_is_503_when_postgres_is_unreachable()
    {
        using var host = Start(("ConnectionStrings:coffeeshop", "Host=127.0.0.1;Port=1;Database=coffeeshop;Username=x;Password=x;Timeout=1"));
        using var client = host.CreateClient();

        using var alive = await client.GetAsync(new Uri("/alive", UriKind.Relative), TestContext.Current.CancellationToken);
        using var health = await client.GetAsync(new Uri("/health", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, health.StatusCode);
    }

    private static WebApplicationFactory<Program> Start(params (string Key, string Value)[] settings)
    {
        var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            foreach (var (key, value) in settings)
            {
                web.UseSetting(key, value);
            }
        });
        _ = factory.Server; // build and start the host
        return factory;
    }

    private static List<string> Routes(WebApplicationFactory<Program> host) =>
        [.. host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/'))];

    private static IEnumerable<string> ConsumerGroups(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<ConsumerTopology>().Groups.Keys;
}

/// <summary>A module that reads Catalog through <c>ICatalogQueries</c>.</summary>
public sealed class NeedsCatalogModule : IModule
{
    public string Name => "needscatalog";

    public IReadOnlyCollection<Type> RequiredQueries => [typeof(Catalog.Contracts.ICatalogQueries)];

    public void Register(Microsoft.Extensions.Hosting.IHostApplicationBuilder builder)
    {
    }

    public void Map(Microsoft.AspNetCore.Builder.WebApplication app)
    {
    }
}

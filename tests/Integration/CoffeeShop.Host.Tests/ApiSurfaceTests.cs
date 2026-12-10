using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CoffeeShop.Modularity;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Host.Tests;

/// <summary>The host's public surface (T15): routes, default deny, rate limits, CORS, headers, body limits, OpenAPI.</summary>
public sealed class ApiSurfaceTests
{
    private static readonly string[] HostPrefixes = ["/health", "/alive", "/openapi", "/bff", "/dev"];
    private static readonly Guid Store = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static TestCaller Manager => TestCaller.User(CoffeeShopRoles.Manager, Store);

    [Fact]
    public void Every_route_belongs_to_its_module_prefix_or_to_the_host()
    {
        using var host = TestHosts.Create(("Modules:Loyalty:Enabled", "true"), ("Modules:Notifications:Enabled", "true"));
        var modules = host.Services.GetRequiredService<ModuleCatalog>().Enabled;
        var routes = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Select(e => "/" + e.RoutePattern.RawText!.TrimStart('/')).ToList();

        Assert.Equal(7, modules.Count);
        Assert.All(modules, m => Assert.Contains($"/api/{m.Name}/_ping", routes));
        Assert.All(routes, route => Assert.True(
            modules.Any(m => ModuleExtensions.IsOwnRoute(m, route)) || HostPrefixes.Any(p => new PathString(route).StartsWithSegments(p)),
            $"{route} is outside every module prefix and the host's routes"));
    }

    [Fact]
    public void A_module_that_maps_a_route_outside_its_prefix_fails_at_startup()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddModules(typeof(StrayModule));
        using var app = builder.Build();

        var ex = Assert.Throws<InvalidOperationException>(() => app.MapModules());

        Assert.Contains("/stray/route", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/api/catalog/staff")]
    [InlineData("/api/ordering/orders/0198f0c4-0000-7000-8000-000000000000")]
    [InlineData("/api/payments/payments/0198f0c4-0000-7000-8000-000000000000")]
    [InlineData("/bff/pos/bootstrap")]
    public async Task Protected_routes_return_401_without_a_token(string path)
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();

        using var response = await client.GetAsync(path, caller: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEmpty(response.Headers.WwwAuthenticate);
    }

    [Fact]
    public async Task Probes_ping_jwks_and_the_psp_webhook_are_anonymous()
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();

        using var alive = await client.GetAsync("/alive", caller: null);
        using var ping = await client.GetAsync("/api/payments/_ping", caller: null);
        using var jwks = await client.GetAsync("/api/catalog/.well-known/staff-jwks.json", caller: null);
        using var webhook = await client.PostAsync(new Uri("/webhooks/psp/fake", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ping.StatusCode);
        Assert.Equal(HttpStatusCode.OK, jwks.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, webhook.StatusCode);   // reachable without a token; rejected for the missing signature
    }

    [Fact]
    public async Task Anonymous_calls_are_limited_per_ip_with_429_and_retry_after()
    {
        using var host = TestHosts.Create(("Api:RateLimits:AnonymousPerIpPerMinute", "3"));
        using var client = host.CreateClient();

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            using var response = await client.GetAsync("/api/catalog/_ping", caller: null);
            statuses.Add(response.StatusCode);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
            {
                Assert.InRange(int.Parse(response.Headers.GetValues("Retry-After").Single(), System.Globalization.CultureInfo.InvariantCulture), 1, 60);
            }
        }

        using var alive = await client.GetAsync("/alive", caller: null);   // probes are never limited

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests], statuses);
        Assert.Equal(HttpStatusCode.OK, alive.StatusCode);
    }

    [Fact]
    public async Task Signed_in_callers_are_limited_each_on_their_own()
    {
        using var host = TestHosts.Create(("Api:RateLimits:PerUserPerMinute", "2"));
        using var client = host.CreateClient();
        var first = Manager;
        var second = Manager;

        var firstStatuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var response = await client.GetAsync("/api/nothing-here", first);
            firstStatuses.Add(response.StatusCode);
        }

        using var other = await client.GetAsync("/api/nothing-here", second);

        Assert.Equal([HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.TooManyRequests], firstStatuses);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
    }

    [Fact]
    public async Task Pin_sign_ins_are_limited_per_device()
    {
        using var host = TestHosts.Create(("Api:RateLimits:PinSessionsPerDevicePerMinute", "2"));
        using var client = host.CreateClient();
        var device = TestCaller.Device(Store);

        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 3; i++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/catalog/staff/pin-sessions")
            {
                Content = JsonContent.Create(new { staffId = Guid.CreateVersion7(), pin = "0000" }),
            };
            using var response = await client.SendAsync(request, device);
            statuses.Add(response.StatusCode);
        }

        // No database here: the first two fail inside the endpoint, the third never gets there.
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuses[..2]);
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[2]);
    }

    [Fact]
    public async Task Cors_allows_only_the_configured_pwa_origins()
    {
        using var host = TestHosts.Create(("Api:AllowedOrigins:0", "https://pos.example.com"));
        using var client = host.CreateClient();

        using var allowed = await client.SendAsync(Preflight("https://pos.example.com"), Ct);
        using var other = await client.SendAsync(Preflight("https://evil.example.com"), Ct);

        Assert.Equal("https://pos.example.com", allowed.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("x-staff-token", allowed.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
        Assert.False(other.Headers.Contains("Access-Control-Allow-Origin"));

        static HttpRequestMessage Preflight(string origin)
        {
            var request = new HttpRequestMessage(HttpMethod.Options, "/api/catalog/staff");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "GET");
            request.Headers.Add("Access-Control-Request-Headers", "authorization,x-staff-token");
            return request;
        }
    }

    [Fact]
    public async Task Internal_headers_are_stripped_and_security_headers_are_set()
    {
        // A terminal middleware after the host's pipeline echoes the request headers it still sees.
        using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web.ConfigureTestServices(services =>
        {
            services.UseFakeEntra();
            services.AddSingleton<IStartupFilter, EchoHeaders>();
        }));
        using var client = host.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/echo-headers");
        request.Headers.Add("X-Internal-Caller", "trusted");
        request.Headers.Add("X-Other", "kept");

        using var response = await client.SendAsync(request, Manager);
        var seen = await response.Content.ReadFromJsonAsync<Dictionary<string, string>>(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(seen!.Keys, k => k.StartsWith("X-Internal-", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("kept", seen["X-Other"]);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Contains("camera=()", response.Headers.GetValues("Permissions-Policy").Single(), StringComparison.Ordinal);
        Assert.False(response.Headers.Contains("Server"));
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));   // Development (localhost): no HSTS
    }

    [Fact]
    public async Task Hsts_and_the_security_headers_are_on_every_response_outside_development_even_errors()
    {
        using var host = TestHosts.Create((Microsoft.Extensions.Hosting.SecurityHeadersExtensions.HstsSetting, "true"));
        using var client = host.CreateClient();

        using var health = await client.GetAsync("/alive", caller: null);
        using var denied = await client.GetAsync("/api/catalog/staff", caller: null);

        foreach (var response in new[] { health, denied })
        {
            Assert.Equal("max-age=31536000; includeSubDomains", response.Headers.GetValues("Strict-Transport-Security").Single());
            Assert.Equal("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
    }

    [Fact]
    public async Task Bodies_over_256_kb_are_rejected_except_where_an_endpoint_allows_more()
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();

        using var tooBig = await client.SendAsync(Post("/api/catalog/staff", 300 * 1024), Manager);
        using var webhookOk = await client.SendAsync(Post("/webhooks/psp/fake", 600 * 1024), caller: null);
        using var webhookTooBig = await client.SendAsync(Post("/webhooks/psp/fake", 2 * 1024 * 1024), caller: null);

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, webhookOk.StatusCode); // read, then rejected for the missing signature
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, webhookTooBig.StatusCode);

        static HttpRequestMessage Post(string path, int bytes) =>
            new(HttpMethod.Post, path) { Content = new ByteArrayContent(new byte[bytes]) { Headers = { ContentType = new("application/json") } } };
    }

    [Fact]
    public async Task Each_module_has_its_own_openapi_document_in_development()
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();

        var catalog = await client.GetFromJsonAsync<JsonElement>("/openapi/catalog.json", Ct);
        var hostDocument = await client.GetFromJsonAsync<JsonElement>("/openapi/host.json", Ct);

        var paths = catalog.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        Assert.Contains("/api/catalog/staff/roster", paths);
        Assert.All(paths, p => Assert.StartsWith("/api/catalog/", p, StringComparison.Ordinal));
        Assert.Equal(["/bff/pos/bootstrap"], hostDocument.GetProperty("paths").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public async Task Development_issuer_stands_in_for_entra_when_switched_on()
    {
        using var off = TestHosts.Create();
        using var on = TestHosts.Create(("Security:DevelopmentIssuer:Enabled", "true"));
        using var offClient = off.CreateClient();
        using var onClient = on.CreateClient();
        var body = new { roles = new[] { CoffeeShopRoles.Manager }, storeId = Store };

        using var refused = await offClient.PostAsJsonAsync("/dev/token", body, Ct);
        using var issued = await onClient.PostAsJsonAsync("/dev/token", body, Ct);
        var token = (await issued.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/nothing-here");
        request.Headers.Authorization = new("Bearer", token);
        using var withToken = await onClient.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);   // no such route, and default deny
        Assert.Equal(HttpStatusCode.OK, issued.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, withToken.StatusCode);      // signed in: past authentication
    }

    [Fact]
    public void Development_issuer_refuses_to_start_outside_development()
    {
        var ex = Assert.ThrowsAny<Exception>(() =>
        {
            using var host = new WebApplicationFactory<Program>().WithWebHostBuilder(web => web
                .UseEnvironment("Production")
                .UseSetting("Security:DevelopmentIssuer:Enabled", "true"));
            _ = host.Services;
        });

        Assert.Contains("DevelopmentIssuer", ex.ToString(), StringComparison.Ordinal);
    }

    private sealed class EchoHeaders : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            next(app);
            app.Run(context => context.Request.Path == "/echo-headers"
                ? context.Response.WriteAsJsonAsync(context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString()))
                : Task.CompletedTask);
        };
    }
}

/// <summary>A module that breaks the prefix rule.</summary>
public sealed class StrayModule : IModule
{
    public string Name => "stray";

    public void Register(Microsoft.Extensions.Hosting.IHostApplicationBuilder builder)
    {
    }

    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapGet("/api/stray/fine", () => "ok");
        app.MapGet("/stray/route", () => "not ok");
    }
}

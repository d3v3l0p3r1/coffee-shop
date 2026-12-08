using System.Net;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CoffeeShop.Host.Tests;

public sealed class HostStartupTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Host_starts_with_all_modules_and_answers_alive()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri("/alive", UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/catalog/menu/not-a-guid")]
    [InlineData("/api/loyalty/some-customer")]          // Loyalty is off by default
    public async Task Unknown_or_disabled_routes_return_404_to_a_signed_in_caller_and_401_to_anyone_else(string path)
    {
        using var host = TestHosts.Create();
        using var client = host.CreateClient();
        var manager = TestCaller.User(CoffeeShopRoles.Manager, Guid.CreateVersion7());

        using var signedIn = await client.GetAsync(path, manager);
        using var anonymous = await client.GetAsync(path, caller: null);

        Assert.Equal(HttpStatusCode.NotFound, signedIn.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }
}

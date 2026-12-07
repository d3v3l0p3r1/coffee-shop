using System.Net;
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
    public async Task Unknown_or_disabled_routes_return_404(string path)
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}

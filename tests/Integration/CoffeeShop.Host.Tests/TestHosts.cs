using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

namespace CoffeeShop.Host.Tests;

/// <summary>The host with a fake Entra issuer (tokens from <see cref="TestIdentity"/>) and extra settings.</summary>
internal static class TestHosts
{
    public static WebApplicationFactory<Program> Create(params (string Key, string Value)[] settings) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            foreach (var (key, value) in settings)
            {
                web.UseSetting(key, value);
            }

            web.ConfigureTestServices(services => services.UseFakeEntra());
        });

    /// <summary>Sends <paramref name="request"/> as <paramref name="caller"/> (anonymous when null).</summary>
    public static Task<HttpResponseMessage> SendAsync(this HttpClient client, HttpRequestMessage request, TestCaller? caller)
    {
        caller?.Authorize(request);
        return client.SendAsync(request, TestContext.Current.CancellationToken);
    }

    public static Task<HttpResponseMessage> GetAsync(this HttpClient client, string path, TestCaller? caller) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Get, path), caller);
}

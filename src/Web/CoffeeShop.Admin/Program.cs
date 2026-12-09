using System.Net.Http.Json;
using CoffeeShop.Admin;
using CoffeeShop.Admin.Api;
using CoffeeShop.Admin.Auth;
using CoffeeShop.Web.Shared;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Runtime settings from the static host (one image for every environment).
ClientOptions options;
using (var config = new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) })
{
    options = await config.GetFromJsonAsync<ClientOptions>("client-config.json", CoffeeShopApi.Json)
        ?? throw new InvalidOperationException("client-config.json is empty.");
}

var services = builder.Services;
services.AddSingleton(options);
services.AddSingleton(TimeProvider.System);
services.AddMudServices();

if (options.Auth.Mode == DeviceAuthModes.Development)
{
    // Locally the host's POST /dev/token stands in for Entra ID: the sign-in page picks the role.
    services.AddSingleton<DevelopmentAdminSession>();
    services.AddSingleton<IAdminSession>(sp => sp.GetRequiredService<DevelopmentAdminSession>());
}
else
{
    services.AddMsalAuthentication(msal =>
    {
        msal.ProviderOptions.Authentication.Authority = options.Auth.Authority;
        msal.ProviderOptions.Authentication.ClientId = options.Auth.ClientId;
        msal.ProviderOptions.Authentication.ValidateAuthority = true;
        msal.ProviderOptions.LoginMode = "redirect";
        if (options.Auth.Scope is { } scope)
        {
            msal.ProviderOptions.DefaultAccessTokenScopes.Add(scope);
        }
    });
    services.AddSingleton<IAdminSession, EntraAdminSession>();
}

services.AddSingleton(sp => new AdminApi(
    new HttpClient(new AdminAuthHandler(sp.GetRequiredService<IAdminSession>()) { InnerHandler = new HttpClientHandler() })
    {
        BaseAddress = options.ApiBaseUrl,
    }));

await builder.Build().RunAsync();

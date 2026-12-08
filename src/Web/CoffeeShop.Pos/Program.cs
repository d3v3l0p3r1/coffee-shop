using System.Net.Http.Json;
using CoffeeShop.Pos;
using CoffeeShop.Pos.Kds;
using CoffeeShop.Pos.Orders;
using CoffeeShop.Web.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Runtime settings from the static host (one image for every environment; never cached by the service worker).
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
services.AddSingleton<StaffSession>();

if (options.Auth.Mode == DeviceAuthModes.Development)
{
    // Locally the host's POST /dev/token stands in for the device's Entra account.
    // The device is a counter POS or a barista display: the path it was opened on decides (one kind per device).
    services.AddSingleton<IDeviceTokenProvider>(sp => new DevelopmentDeviceTokenProvider(
        new HttpClient(), options, sp.GetRequiredService<TimeProvider>(), PosRoles.For(sp.GetRequiredService<NavigationManager>())));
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
    services.AddSingleton<IDeviceTokenProvider, MsalDeviceTokenProvider>();
}

services.AddSingleton(sp => new CoffeeShopApi(
    new HttpClient(new ApiAuthHandler(sp.GetRequiredService<IDeviceTokenProvider>(), sp.GetRequiredService<StaffSession>()) { InnerHandler = new HttpClientHandler() })
    {
        BaseAddress = options.ApiBaseUrl,
    },
    sp.GetRequiredService<StaffSession>()));
services.AddSingleton<OrdersHubClient>();
services.AddSingleton<PosState>();
services.AddSingleton<Cart>();
services.AddSingleton<Checkout>();
services.AddSingleton<KdsHubClient>();
services.AddSingleton<IKdsFeed>(sp => sp.GetRequiredService<KdsHubClient>());
services.AddSingleton<TicketBoard>();
services.AddSingleton<IKdsDevice, BrowserKdsDevice>();

await builder.Build().RunAsync();

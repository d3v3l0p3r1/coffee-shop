using CoffeeShop.Web.Shared;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace CoffeeShop.Pos;

/// <summary>Entra mode: the device account's token for the API scope (MSAL; sign-in once per tablet).</summary>
internal sealed class MsalDeviceTokenProvider(IServiceProvider services) : IDeviceTokenProvider
{
    // Resolved lazily: IAccessTokenProvider is scoped to the app's root scope in Blazor WebAssembly.
    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var provider = services.GetRequiredService<IAccessTokenProvider>();
        var result = await provider.RequestAccessToken();
        return result.TryGetToken(out var token) ? token.Value : null;
    }
}

/// <summary>Device roles of the app: a counter POS, or a barista display (opened on <c>/kds</c>).</summary>
internal static class PosRoles
{
    public const string Device = "PosDevice";
    public const string KdsDevice = "KdsDevice";

    public static string For(NavigationManager navigation) =>
        navigation.ToBaseRelativePath(navigation.Uri).StartsWith("kds", StringComparison.OrdinalIgnoreCase) ? KdsDevice : Device;
}

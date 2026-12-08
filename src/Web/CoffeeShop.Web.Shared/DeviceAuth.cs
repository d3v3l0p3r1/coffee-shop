using System.Net.Http.Json;

namespace CoffeeShop.Web.Shared;

/// <summary>The device's access token for the API (Entra ID device account, or the development issuer locally).</summary>
public interface IDeviceTokenProvider
{
    /// <summary>A valid access token, or <see langword="null"/> when the device is not signed in.</summary>
    Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Development mode: asks the host's <c>POST /dev/token</c> (enabled in Development only) for a device token of the
/// configured store, and renews it a minute before it expires.
/// </summary>
public sealed class DevelopmentDeviceTokenProvider(HttpClient http, ClientOptions options, TimeProvider clock, string role) : IDeviceTokenProvider, IDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly Guid _objectId = Guid.CreateVersion7();
    private string? _token;
    private DateTimeOffset _expiresAt;

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_token is null || _expiresAt - clock.GetUtcNow() < TimeSpan.FromMinutes(1))
            {
                using var response = await http.PostAsJsonAsync(
                    new Uri(options.ApiBaseUrl, "dev/token"),
                    new { roles = new[] { role }, storeId = options.Auth.StoreId, objectId = _objectId },
                    cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    throw await ApiException.FromAsync(response, cancellationToken);
                }

                var token = await response.Content.ReadFromJsonAsync<DevToken>(cancellationToken)
                    ?? throw new ApiException("The development issuer sent no token.");
                (_token, _expiresAt) = (token.AccessToken, token.ExpiresAt);
            }

            return _token;
        }
        finally
        {
            _lock.Release();
        }
    }

    public void Dispose() => _lock.Dispose();

    private sealed record DevToken(string AccessToken, DateTimeOffset ExpiresAt);
}

/// <summary>Adds the device token (<c>Authorization: Bearer</c>) and the staff token (<c>X-Staff-Token</c>) to API calls.</summary>
public sealed class ApiAuthHandler(IDeviceTokenProvider device, StaffSession staff) : DelegatingHandler
{
    public const string StaffTokenHeader = "X-Staff-Token";

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await device.GetAccessTokenAsync(cancellationToken) is { } token)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        if (staff.IsSignedIn)
        {
            request.Headers.Remove(StaffTokenHeader);
            request.Headers.Add(StaffTokenHeader, staff.Token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}

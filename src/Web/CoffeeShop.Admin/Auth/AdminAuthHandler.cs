namespace CoffeeShop.Admin.Auth;

/// <summary>Adds the signed-in person's access token (<c>Authorization: Bearer</c>) to API calls.</summary>
public sealed class AdminAuthHandler(IAdminSession session) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await session.GetAccessTokenAsync(cancellationToken) is { } token)
        {
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}

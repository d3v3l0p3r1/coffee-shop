using System.Security.Claims;
using CoffeeShop.Web.Shared;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.WebAssembly.Authentication;

namespace CoffeeShop.Admin.Auth;

/// <summary>Roles that may use the back office.</summary>
public static class AdminRoles
{
    public const string Manager = nameof(Manager);
    public const string Owner = nameof(Owner);
    public const string Admin = nameof(Admin);

    public static IReadOnlyList<string> All { get; } = [Manager, Owner, Admin];
}

/// <summary>
/// The person signed in to the back office and their roles (T22): Entra ID (app <c>coffeeshop-admin</c>) in Azure, the
/// host's development issuer locally. Pages use <see cref="AdminSessionExtensions.CanEditStore"/> and friends; the API enforces the same rules.
/// </summary>
public interface IAdminSession : IDeviceTokenProvider
{
    event Action? Changed;

    bool IsSignedIn { get; }

    string? Name { get; }

    IReadOnlySet<string> Roles { get; }

    /// <summary>Restore a sign-in (Entra: the MSAL account in the browser).</summary>
    Task InitializeAsync();

    Task SignOutAsync();
}

public static class AdminSessionExtensions
{
    /// <summary>Menu, modifier groups and staff: Manager, Owner, Admin (policy <c>Manager</c>).</summary>
    public static bool CanManageMenu(this IAdminSession session) => session.Roles.Overlaps(AdminRoles.All);

    /// <summary>Store settings, tax rates and rules, the audit log: Owner and Admin (policy <c>Owner</c>).</summary>
    public static bool CanEditStore(this IAdminSession session) =>
        session.Roles.Contains(AdminRoles.Owner) || session.Roles.Contains(AdminRoles.Admin);

    /// <summary>A manager may not give anyone the Owner role.</summary>
    public static bool CanAssignOwner(this IAdminSession session) => session.CanEditStore();
}

/// <summary>
/// Development: pick a role on the sign-in page; the token comes from the host's <c>POST /dev/token</c> for the
/// configured store. The choice lives in memory, so a reload signs out.
/// </summary>
public sealed class DevelopmentAdminSession(ClientOptions options, TimeProvider clock) : IAdminSession, IDisposable
{
    private DevelopmentDeviceTokenProvider? _tokens;
    private string? _role;

    public event Action? Changed;

    public bool IsSignedIn => _role is not null;

    public string? Name => _role is null ? null : $"Dev {_role}";

    public IReadOnlySet<string> Roles => _role is null ? new HashSet<string>() : new HashSet<string> { _role };

    public Task InitializeAsync() => Task.CompletedTask;

    public void SignIn(string role)
    {
        _tokens?.Dispose();
        _tokens = new DevelopmentDeviceTokenProvider(new HttpClient(), options, clock, role);
        _role = role;
        Changed?.Invoke();
    }

    public Task SignOutAsync()
    {
        _tokens?.Dispose();
        _tokens = null;
        _role = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) =>
        _tokens?.GetAccessTokenAsync(cancellationToken) ?? Task.FromResult<string?>(null);

    public void Dispose() => _tokens?.Dispose();
}

/// <summary>Entra ID via MSAL: roles from the token's <c>roles</c> claims.</summary>
public sealed class EntraAdminSession(IServiceProvider services, AuthenticationStateProvider authentication) : IAdminSession
{
    private ClaimsPrincipal _user = new(new ClaimsIdentity());

    public event Action? Changed;

    public bool IsSignedIn => _user.Identity?.IsAuthenticated == true;

    public string? Name => _user.FindFirst("name")?.Value ?? _user.Identity?.Name;

    public IReadOnlySet<string> Roles => _user.FindAll("roles").Concat(_user.FindAll(ClaimTypes.Role)).Select(c => c.Value).ToHashSet();

    public async Task InitializeAsync()
    {
        authentication.AuthenticationStateChanged += async state =>
        {
            _user = (await state).User;
            Changed?.Invoke();
        };
        _user = (await authentication.GetAuthenticationStateAsync()).User;
        Changed?.Invoke();
    }

    public Task SignOutAsync()
    {
        services.GetRequiredService<Microsoft.AspNetCore.Components.NavigationManager>().NavigateToLogout("authentication/logout");
        return Task.CompletedTask;
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var result = await services.GetRequiredService<IAccessTokenProvider>().RequestAccessToken();
        return result.TryGetToken(out var token) ? token.Value : null;
    }
}

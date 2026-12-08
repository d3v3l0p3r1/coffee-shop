namespace CoffeeShop.Web.Shared;

/// <summary>
/// Runtime settings of a shop PWA, served by its static host as <c>/client-config.json</c> (not cached by the service
/// worker, so one image runs in every environment).
/// </summary>
public sealed record ClientOptions
{
    /// <summary>Base URL of the API (the host), e.g. <c>https://api.example.com/</c>.</summary>
    public required Uri ApiBaseUrl { get; init; }

    /// <summary>How the device signs in.</summary>
    public DeviceAuthOptions Auth { get; init; } = new();

    /// <summary>The staff member is signed out after this long without a touch. Default 2 min.</summary>
    public int IdleLockSeconds { get; init; } = 120;
}

/// <summary>Device sign-in: Entra ID (MSAL) in Azure, the host's development issuer locally.</summary>
public sealed record DeviceAuthOptions
{
    /// <summary><c>Entra</c> or <c>Development</c>.</summary>
    public string Mode { get; init; } = DeviceAuthModes.Entra;

    /// <summary>Development mode: the store the device belongs to.</summary>
    public Guid? StoreId { get; init; }

    /// <summary>Entra mode: authority, e.g. <c>https://login.microsoftonline.com/&lt;tenant&gt;</c>.</summary>
    public string? Authority { get; init; }

    /// <summary>Entra mode: client id of the PWA's app registration.</summary>
    public string? ClientId { get; init; }

    /// <summary>Entra mode: the API scope, e.g. <c>api://coffeeshop-api/.default</c>.</summary>
    public string? Scope { get; init; }
}

/// <summary>Values of <see cref="DeviceAuthOptions.Mode"/>.</summary>
public static class DeviceAuthModes
{
    public const string Entra = nameof(Entra);
    public const string Development = nameof(Development);
}

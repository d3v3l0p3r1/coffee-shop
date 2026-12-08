namespace CoffeeShop.Security;

/// <summary>Configuration section <c>Security</c>.</summary>
public sealed class SecurityOptions
{
    public const string SectionName = "Security";

    public EntraOptions Entra { get; set; } = new();

    public StaffTokenOptions StaffToken { get; set; } = new();
}

/// <summary><c>Security:Entra</c>: validation of Entra ID access tokens for <c>coffeeshop-api</c>.</summary>
public sealed class EntraOptions
{
    /// <summary>Login host. Default <c>https://login.microsoftonline.com/</c>.</summary>
    public string Instance { get; set; } = "https://login.microsoftonline.com/";

    /// <summary>Directory (tenant) id. Empty: Entra tokens are not accepted (local runs and tests set keys directly).</summary>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>Accepted audiences: the API's application id URI and client id. Default <c>api://coffeeshop-api</c>.</summary>
    public string[] Audiences { get; set; } = ["api://coffeeshop-api"];

    /// <summary>
    /// Claim that carries the user's store: the directory extension attribute emitted as optional claim,
    /// <c>extension_&lt;appIdWithoutDashes&gt;_storeId</c> (design choice, T14). <c>store_id</c> is always accepted too.
    /// </summary>
    public string StoreIdClaim { get; set; } = "store_id";

    /// <summary><c>{Instance}{TenantId}/v2.0</c>.</summary>
    public string Authority => $"{Instance.TrimEnd('/')}/{TenantId}/v2.0";
}

/// <summary><c>Security:StaffToken</c>: staff session tokens issued after a PIN sign-in.</summary>
public sealed class StaffTokenOptions
{
    public const string DefaultIssuer = "coffeeshop-staff";
    public const string DefaultAudience = "coffeeshop-api";

    public string Issuer { get; set; } = DefaultIssuer;

    public string Audience { get; set; } = DefaultAudience;

    /// <summary>Token lifetime. At most 12 hours (spec); default 12 hours.</summary>
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(12);

    /// <summary>
    /// Key Vault URI (<c>https://kv-….vault.azure.net/</c>). Falls back to <c>KeyVault:Uri</c>. Empty: tokens are signed
    /// with an in-memory RSA key that changes on every start (Development and tests only; Production refuses to start).
    /// </summary>
    public string? KeyVaultUri { get; set; }

    /// <summary>RSA key in Key Vault that signs staff tokens. The key never leaves the vault.</summary>
    public string KeyName { get; set; } = "staff-token-signing";
}

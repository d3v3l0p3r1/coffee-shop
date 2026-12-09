using Azure.Extensions.AspNetCore.Configuration.Secrets;
using Azure.Identity;
using Azure.Security.KeyVault.Secrets;

namespace CoffeeShop.Host;

/// <summary>
/// With <c>KeyVault:Uri</c> set (Azure), the PSP secrets come from Key Vault into configuration: secret
/// <c>Psp--Stripe--ApiKey</c> becomes <c>Psp:Stripe:ApiKey</c> (T23). Only <c>Psp--</c> secrets are loaded, and only the
/// Payments module reads that section. Managed identity (<c>AZURE_CLIENT_ID</c>), role Key Vault Secrets User (infra).
/// </summary>
internal static class KeyVaultSecrets
{
    public static WebApplicationBuilder AddKeyVaultSecrets(this WebApplicationBuilder builder)
    {
        if (builder.Configuration["KeyVault:Uri"] is { Length: > 0 } vault)
        {
            builder.Configuration.AddAzureKeyVault(
                new SecretClient(new Uri(vault), new DefaultAzureCredential()),
                new AzureKeyVaultConfigurationOptions { Manager = new PrefixSecretManager("Psp--"), ReloadInterval = TimeSpan.FromHours(1) });
        }

        return builder;
    }

    private sealed class PrefixSecretManager(string prefix) : KeyVaultSecretManager
    {
        public override bool Load(SecretProperties secret) => secret.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }
}

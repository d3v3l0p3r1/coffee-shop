using Microsoft.Extensions.Configuration;

namespace CoffeeShop.Modularity;

/// <summary>
/// Reads per-module settings from the <c>Modules:&lt;Name&gt;</c> configuration section.
/// T05 replaces this with the full <c>IModule</c> registration; the configuration keys stay the same.
/// </summary>
public static class ModuleSettings
{
    /// <summary>Configuration section that holds one sub-section per module.</summary>
    public const string SectionName = "Modules";

    /// <summary>
    /// Returns <c>Modules:&lt;name&gt;:Enabled</c>, or <paramref name="defaultValue"/> when the key is missing.
    /// A disabled module registers nothing: no endpoints, no DbContext, no consumers.
    /// </summary>
    public static bool IsModuleEnabled(this IConfiguration configuration, string name, bool defaultValue = true)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return configuration.GetValue($"{SectionName}:{name}:Enabled", defaultValue);
    }
}

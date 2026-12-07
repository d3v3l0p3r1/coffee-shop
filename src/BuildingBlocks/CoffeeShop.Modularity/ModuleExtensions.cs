using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Modularity;

/// <summary>Host-side registration of modules.</summary>
public static class ModuleExtensions
{
    /// <summary>Configuration section that holds one sub-section per module, e.g. <c>Modules:Ordering:Enabled</c>.</summary>
    public const string SectionName = "Modules";

    /// <summary>
    /// Creates every module, registers the enabled ones and remembers them for <see cref="MapModules"/>.
    /// Throws at startup when an enabled module needs a query interface that no enabled module provides.
    /// </summary>
    public static IHostApplicationBuilder AddModules(this IHostApplicationBuilder builder, params Type[] moduleTypes)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(moduleTypes);

        var all = moduleTypes.Select(CreateModule).ToList();
        var duplicate = all.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
        {
            throw new InvalidOperationException($"Two modules use the name '{duplicate.Key}'.");
        }

        var enabled = all.Where(m => IsEnabled(builder.Configuration, m)).ToList();
        ValidateQueries(builder.Configuration, enabled, all);

        foreach (var module in enabled)
        {
            module.Register(builder);
        }

        builder.Services.AddSingleton(new ModuleCatalog(all, enabled));
        return builder;
    }

    /// <summary>
    /// Maps the endpoints of every enabled module (plus <c>/api/&lt;module&gt;/_ping</c> for the deployment smoke test)
    /// and tags each request's activity with <c>module=&lt;name&gt;</c>.
    /// </summary>
    public static WebApplication MapModules(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var catalog = app.Services.GetRequiredService<ModuleCatalog>();

        app.Use(async (context, next) =>
        {
            if (Activity.Current is { } activity && ModuleOf(context.Request.Path, catalog) is { } module)
            {
                activity.SetTag("module", module);
            }

            await next(context);
        });

        foreach (var module in catalog.Enabled)
        {
            // Deployment smoke test (T12): proves the module is enabled and routed in this revision.
            app.MapGet($"/api/{module.Name}/_ping", () => Results.Ok(new { module = module.Name }))
                .ExcludeFromDescription();
            module.Map(app);
        }

        return app;
    }

    /// <summary>Whether <paramref name="module"/> is enabled in <paramref name="configuration"/>.</summary>
    public static bool IsEnabled(IConfiguration configuration, IModule module)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(module);
        return configuration.GetValue($"{SectionName}:{module.Name}:Enabled", module.EnabledByDefault);
    }

    private static IModule CreateModule(Type type)
    {
        if (!typeof(IModule).IsAssignableFrom(type) || type.IsAbstract)
        {
            throw new ArgumentException($"{type.FullName} is not a concrete {nameof(IModule)}.", nameof(type));
        }

        return (IModule)(Activator.CreateInstance(type)
            ?? throw new InvalidOperationException($"Could not create module {type.FullName}."));
    }

    private static void ValidateQueries(IConfiguration configuration, List<IModule> enabled, List<IModule> all)
    {
        var provided = enabled.SelectMany(m => m.ProvidedQueries).ToHashSet();
        foreach (var module in enabled)
        {
            foreach (var query in module.RequiredQueries.Where(q => !provided.Contains(q)))
            {
                var owner = all.FirstOrDefault(m => m.ProvidedQueries.Contains(query));
                var ownerName = owner?.Name ?? "(no module)";
                var baseUrl = owner is null ? null : configuration[$"{SectionName}:{owner.Name}:BaseUrl"];
                throw new InvalidOperationException(baseUrl is null
                    ? $"Module '{module.Name}' needs {query.Name} from module '{ownerName}', which is disabled. " +
                      $"Enable it or set {SectionName}:{ownerName}:BaseUrl to its service (HTTP clients arrive with T44)."
                    : $"Module '{module.Name}' needs {query.Name} from '{ownerName}' at {baseUrl}, " +
                      "but HTTP query clients are not implemented yet (T44).");
            }
        }
    }

    private static string? ModuleOf(PathString path, ModuleCatalog catalog)
    {
        if (!path.StartsWithSegments("/api", out var rest) && !path.StartsWithSegments("/hubs", out rest))
        {
            return null;
        }

        var segment = rest.Value?.TrimStart('/').Split('/', 2)[0];
        return catalog.Enabled.FirstOrDefault(m => string.Equals(m.Name, segment, StringComparison.OrdinalIgnoreCase))?.Name;
    }
}

/// <summary>All known modules and the enabled ones, available from DI after <see cref="ModuleExtensions.AddModules"/>.</summary>
public sealed class ModuleCatalog(IReadOnlyList<IModule> all, IReadOnlyList<IModule> enabled)
{
    /// <summary>Every module passed to <c>AddModules</c>.</summary>
    public IReadOnlyList<IModule> All { get; } = all;

    /// <summary>Modules whose <c>Modules:&lt;Name&gt;:Enabled</c> is true.</summary>
    public IReadOnlyList<IModule> Enabled { get; } = enabled;
}

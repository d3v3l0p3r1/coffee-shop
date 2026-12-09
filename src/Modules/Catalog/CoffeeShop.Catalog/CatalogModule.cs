using System.Text.Json.Serialization;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Catalog.Features.Audit;
using CoffeeShop.Catalog.Features.Images;
using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Catalog.Features.Staff;
using CoffeeShop.Catalog.Features.Stores;
using CoffeeShop.Modularity;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Catalog;

/// <summary>Catalog module: menu (categories, items, sizes, modifiers, combos, recipes, images), stores and sales tax settings, staff profiles and PIN sign-in. Owns the <c>catalog</c> schema.</summary>
public sealed class CatalogModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "catalog";

    string IModule.Name => Name;

    /// <inheritdoc />
    public IReadOnlyCollection<Type> ProvidedQueries => [typeof(ICatalogQueries)];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddModuleDbContext<CatalogDbContext>(Name);
        builder.Services.AddScoped<ICatalogQueries, CatalogQueries>();
        builder.Services.AddSingleton<MenuCache>();
        builder.Services.AddScoped<MenuPublisher>();
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddSingleton(MenuImageStore(builder));
        builder.Services.Configure<SeedStoreOptions>(builder.Configuration.GetSection(SeedStoreOptions.SectionName));
        builder.Services.AddSingleton<IModuleDataSeed, StoreSeed>();
        builder.AddStaffTokens();
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapMenu();
        app.MapMenuSetup();
        app.MapMenuImages();
        app.MapStores();
        app.MapStaff();
        app.MapAudit();
    }

    // Azure Blob Storage when Storage:BlobEndpoint is set (Bicep sets it); a local folder otherwise, never in Production.
    private static IMenuImageStore MenuImageStore(IHostApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(StorageOptions.SectionName).Get<StorageOptions>() ?? new StorageOptions();
        if (options.BlobEndpoint is { } endpoint)
        {
            return new BlobMenuImageStore(endpoint);
        }

        if (builder.Environment.IsProduction())
        {
            throw new InvalidOperationException("Storage:BlobEndpoint is required in Production (menu images).");
        }

        return new FileMenuImageStore(options.LocalPath ?? Path.Combine(Path.GetTempPath(), "coffeeshop", "menu-images"));
    }
}

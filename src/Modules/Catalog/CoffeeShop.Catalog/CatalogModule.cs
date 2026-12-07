using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Catalog;

/// <summary>Catalog module: menu items, sizes and prices. Owns the <c>catalog</c> schema.</summary>
public static class CatalogModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "catalog";

    /// <summary>Registers the module's services when <c>Modules:Catalog:Enabled</c> is true (default).</summary>
    public static IHostApplicationBuilder AddCatalogModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Configuration.IsModuleEnabled("Catalog"))
        {
            return builder;
        }

        builder.Services.AddDbContext<CatalogDbContext>(o => o.UseNpgsql(
            builder.Configuration.GetConnectionString("coffeeshop"),
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Name)));
        builder.Services.AddScoped<ICatalogQueries, CatalogQueries>();
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/catalog</c>.</summary>
    public static WebApplication MapCatalogModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.IsModuleEnabled("Catalog"))
        {
            return app;
        }

        var menu = app.MapGroup($"/api/{Name}/menu").WithTags(Name);
        menu.MapGet("/", GetMenu);
        menu.MapGet("/{id:guid}", GetMenuItem);
        menu.MapPost("/", CreateMenuItem);
        menu.MapPut("/{id:guid}/availability", SetAvailability);
        return app;
    }

    private static async Task<IResult> GetMenu(CatalogDbContext db, bool? availableOnly, CancellationToken ct) =>
        TypedResults.Ok(await db.MenuItems
            .Where(x => availableOnly != true || x.IsAvailable)
            .OrderBy(x => x.Category).ThenBy(x => x.Name)
            .ToListAsync(ct));

    private static async Task<IResult> GetMenuItem(Guid id, CatalogDbContext db, CancellationToken ct) =>
        await db.MenuItems.FindAsync([id], ct) is { } item ? TypedResults.Ok(item) : TypedResults.NotFound();

    private static async Task<IResult> CreateMenuItem(MenuItem item, CatalogDbContext db, CancellationToken ct)
    {
        db.MenuItems.Add(item);
        await db.SaveChangesAsync(ct);
        return TypedResults.Created($"/api/{Name}/menu/{item.Id}", item);
    }

    private static async Task<IResult> SetAvailability(Guid id, bool isAvailable, CatalogDbContext db, IEventPublisher events, CancellationToken ct)
    {
        if (await db.MenuItems.FindAsync([id], ct) is not { } item)
        {
            return TypedResults.NotFound();
        }

        item.IsAvailable = isAvailable;
        await db.SaveChangesAsync(ct);
        // TODO(T09): publish through the outbox so the save and the publish cannot diverge.
        await events.PublishAsync(item.Id.ToString(), new MenuItemChanged(item.Id, item.Name, item.IsAvailable), ct);
        return TypedResults.NoContent();
    }
}

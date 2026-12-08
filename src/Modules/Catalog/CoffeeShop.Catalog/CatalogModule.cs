using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Catalog.Features.Staff;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Catalog;

/// <summary>Catalog module: menu items, sizes and prices, staff profiles and PIN sign-in. Owns the <c>catalog</c> schema.</summary>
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
        builder.AddStaffTokens();
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var menu = app.MapGroup($"/api/{Name}/menu").WithTags(Name);
        menu.MapGet("/", GetMenu);
        menu.MapGet("/{id:guid}", GetMenuItem);
        menu.MapPost("/", CreateMenuItem);
        menu.MapPut("/{id:guid}/availability", SetAvailability);
        app.MapStaff();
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

    private static async Task<IResult> SetAvailability(
        Guid id, bool isAvailable, CatalogDbContext db, ICurrentStore store, IEventPublisher events, CancellationToken ct)
    {
        if (await db.MenuItems.FindAsync([id], ct) is not { } item)
        {
            return TypedResults.NotFound();
        }

        if (store.StoreId is not { } storeId)
        {
            return TypedResults.Problem("Unknown store: the token has no store_id.", statusCode: StatusCodes.Status400BadRequest);
        }

        item.IsAvailable = isAvailable;
        item.Version++;
        events.Publish(item.Id.ToString(), new MenuItemAvailabilityChanged(
            item.Id, item.IsAvailable, AvailabilityReason.Manual, IngredientId: null, item.Version)
        { StoreId = storeId });
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}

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

namespace CoffeeShop.Inventory;

/// <summary>Inventory module: stock per store and recipes. Owns the <c>inventory</c> schema.</summary>
public static class InventoryModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "inventory";

    /// <summary>Registers the module's services when <c>Modules:Inventory:Enabled</c> is true (default).</summary>
    public static IHostApplicationBuilder AddInventoryModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Configuration.IsModuleEnabled("Inventory"))
        {
            return builder;
        }

        builder.Services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(
            builder.Configuration.GetConnectionString("coffeeshop"),
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Name)));
        builder.Services.AddEventHandler<OrderCompleted, OrderCompletedHandler>(Name);
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/inventory</c>.</summary>
    public static WebApplication MapInventoryModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.IsModuleEnabled("Inventory"))
        {
            return app;
        }

        var inventory = app.MapGroup($"/api/{Name}").WithTags(Name);
        inventory.MapGet("/{storeId:guid}", GetStock);
        inventory.MapGet("/{storeId:guid}/low", GetLowStock);
        inventory.MapPost("/{storeId:guid}/deliveries", AddDelivery);
        inventory.MapPut("/recipes/{menuItemId:guid}/{size}", SetRecipe);
        return app;
    }

    private static async Task<IResult> GetStock(Guid storeId, InventoryDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await db.Stock.Where(s => s.StoreId == storeId).OrderBy(s => s.Ingredient).ToListAsync(ct));

    private static async Task<IResult> GetLowStock(Guid storeId, InventoryDbContext db, CancellationToken ct) =>
        TypedResults.Ok(await db.Stock.Where(s => s.StoreId == storeId && s.Quantity <= s.ReorderThreshold).ToListAsync(ct));

    // Adds a delivery to stock, creating the ingredient for this store if it is new.
    private static async Task<IResult> AddDelivery(Guid storeId, DeliveryRequest request, InventoryDbContext db, CancellationToken ct)
    {
        var item = await db.Stock.SingleOrDefaultAsync(s => s.StoreId == storeId && s.Ingredient == request.Ingredient, ct);
        if (item is null)
        {
            item = new StockItem { StoreId = storeId, Ingredient = request.Ingredient, Unit = request.Unit, ReorderThreshold = request.ReorderThreshold ?? 0 };
            db.Stock.Add(item);
        }

        item.Quantity += request.Quantity;
        if (request.ReorderThreshold is { } threshold)
        {
            item.ReorderThreshold = threshold;
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(item);
    }

    private static async Task<IResult> SetRecipe(Guid menuItemId, string size, List<RecipeLine> lines, InventoryDbContext db, CancellationToken ct)
    {
        await db.Recipes.Where(r => r.MenuItemId == menuItemId && r.Size == size).ExecuteDeleteAsync(ct);
        db.Recipes.AddRange(lines.Select(l => new RecipeComponent { MenuItemId = menuItemId, Size = size, Ingredient = l.Ingredient, Amount = l.Amount }));
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}

internal sealed record DeliveryRequest(string Ingredient, string Unit, decimal Quantity, decimal? ReorderThreshold);
internal sealed record RecipeLine(string Ingredient, decimal Amount);

using CoffeeShop.Contracts;
using CoffeeShop.Inventory.Api;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddDbContext<InventoryDbContext>(o => o.UseNpgsql(builder.Configuration.GetConnectionString("InventoryDb")));
builder.Services.AddKafkaMessaging(builder.Configuration)
    .AddEventHandler<OrderCompleted, OrderCompletedHandler>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.EnsureCreatedAsync();
}

app.MapHealthChecks("/health");

var inventory = app.MapGroup("/api/inventory");

inventory.MapGet("/{storeId:guid}", async (Guid storeId, InventoryDbContext db) =>
    await db.Stock.Where(s => s.StoreId == storeId).OrderBy(s => s.Ingredient).ToListAsync());

inventory.MapGet("/{storeId:guid}/low", async (Guid storeId, InventoryDbContext db) =>
    await db.Stock.Where(s => s.StoreId == storeId && s.Quantity <= s.ReorderThreshold).ToListAsync());

// Add a delivery to stock, creating the ingredient for this store if it's new.
inventory.MapPost("/{storeId:guid}/deliveries", async (Guid storeId, DeliveryRequest request, InventoryDbContext db) =>
{
    var item = await db.Stock.SingleOrDefaultAsync(s => s.StoreId == storeId && s.Ingredient == request.Ingredient);
    if (item is null)
    {
        item = new StockItem { StoreId = storeId, Ingredient = request.Ingredient, Unit = request.Unit, ReorderThreshold = request.ReorderThreshold ?? 0 };
        db.Stock.Add(item);
    }
    item.Quantity += request.Quantity;
    if (request.ReorderThreshold is { } threshold) item.ReorderThreshold = threshold;
    await db.SaveChangesAsync();
    return Results.Ok(item);
});

inventory.MapPut("/recipes/{menuItemId:guid}/{size}", async (Guid menuItemId, string size, List<RecipeLine> lines, InventoryDbContext db) =>
{
    await db.Recipes.Where(r => r.MenuItemId == menuItemId && r.Size == size).ExecuteDeleteAsync();
    db.Recipes.AddRange(lines.Select(l => new RecipeComponent { MenuItemId = menuItemId, Size = size, Ingredient = l.Ingredient, Amount = l.Amount }));
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.Run();

public sealed record DeliveryRequest(string Ingredient, string Unit, decimal Quantity, decimal? ReorderThreshold);
public sealed record RecipeLine(string Ingredient, decimal Amount);

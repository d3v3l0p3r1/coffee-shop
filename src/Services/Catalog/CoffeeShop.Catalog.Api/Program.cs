using CoffeeShop.Catalog.Api;
using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.AddKafkaMessaging(builder.Configuration);
builder.Services.AddDbContext<CatalogDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("CatalogDb")));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
    await db.Database.EnsureCreatedAsync(); // TODO: switch to EF migrations before the first production deploy.
    await db.SeedAsync();
}

app.MapHealthChecks("/health");

var menu = app.MapGroup("/api/menu");

menu.MapGet("/", async (CatalogDbContext db, bool? availableOnly) =>
    await db.MenuItems.Where(x => availableOnly != true || x.IsAvailable).OrderBy(x => x.Category).ThenBy(x => x.Name).ToListAsync());

menu.MapGet("/{id:guid}", async (Guid id, CatalogDbContext db) =>
    await db.MenuItems.FindAsync(id) is { } item ? Results.Ok(item) : Results.NotFound());

menu.MapPost("/", async (MenuItem item, CatalogDbContext db) =>
{
    db.MenuItems.Add(item);
    await db.SaveChangesAsync();
    return Results.Created($"/api/menu/{item.Id}", item);
});

menu.MapPut("/{id:guid}/availability", async (Guid id, bool isAvailable, CatalogDbContext db, IEventPublisher events) =>
{
    if (await db.MenuItems.FindAsync(id) is not { } item) return Results.NotFound();
    item.IsAvailable = isAvailable;
    await db.SaveChangesAsync();
    await events.PublishAsync(item.Id.ToString(), new MenuItemChanged(item.Id, item.Name, item.IsAvailable));
    return Results.NoContent();
});

app.Run();

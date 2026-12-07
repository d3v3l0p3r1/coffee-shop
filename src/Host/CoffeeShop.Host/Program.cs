using CoffeeShop.Barista;
using CoffeeShop.Catalog;
using CoffeeShop.Host;
using CoffeeShop.Inventory;
using CoffeeShop.Loyalty;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Notifications;
using CoffeeShop.Ordering;
using CoffeeShop.Payments;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.Services.AddKafkaMessaging(builder.Configuration);
if (builder.Configuration.GetConnectionString("coffeeshop") is { Length: > 0 } database)
{
    builder.Services.AddHealthChecks().AddNpgSql(database, name: "postgres", tags: ["ready"]);
}

// builder.AddCoffeeShopAuthentication();   // T14
builder.AddModules(
    typeof(CatalogModule),
    typeof(OrderingModule),
    typeof(PaymentsModule),
    typeof(BaristaModule),
    typeof(InventoryModule),
    typeof(LoyaltyModule),
    typeof(NotificationsModule));

var app = builder.Build();

if (args is ["migrate", ..])
{
    return await app.MigrateModulesAsync();   // T06 fills in the real migrations
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();
app.UseStatusCodePages();
app.MapDefaultEndpoints();
app.MapModules();

await app.RunAsync();
return 0;

/// <summary>Entry point; public so integration tests can start the host with <c>WebApplicationFactory</c>.</summary>
public partial class Program;

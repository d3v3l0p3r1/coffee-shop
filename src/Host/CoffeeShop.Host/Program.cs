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
using CoffeeShop.Persistence;
using CoffeeShop.Security;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.Services.AddOpenApi();
builder.AddKafkaMessaging();
if (builder.Configuration.GetConnectionString("coffeeshop") is { Length: > 0 } database)
{
    var entraAuth = PostgresDataSources.UsesEntraAuth(builder.Configuration);
    builder.Services.AddKeyedSingleton("health", (_, _) => PostgresDataSources.Create(database, entraAuth));
    builder.Services.AddHealthChecks().AddNpgSql(sp => sp.GetRequiredKeyedService<Npgsql.NpgsqlDataSource>("health"), name: "postgres", tags: ["ready"]);
}

builder.AddCoffeeShopAuthentication();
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
    return await app.MigrateModulesAsync(args);
}

if (args is ["bootstrap-db", ..])
{
    return await app.BootstrapDatabaseAsync(args);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseExceptionHandler();

app.UseStatusCodePages();
// Entra token + staff token → effective user; store and actor → ScopeContext (T14). Default policy and rate limits: T15.
app.UseCoffeeShopAuthentication();
app.MapDefaultEndpoints();
app.MapModules();

await app.RunAsync();
return 0;

/// <summary>Entry point; public so integration tests can start the host with <c>WebApplicationFactory</c>.</summary>
public partial class Program;

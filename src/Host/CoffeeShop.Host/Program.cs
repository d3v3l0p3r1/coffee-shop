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

builder.AddKeyVaultSecrets();   // Psp--* secrets (PSP keys) in Azure; nothing locally
builder.AddServiceDefaults();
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
builder.AddApiSurface();   // forwarded headers, CORS, body and rate limits, per-module OpenAPI (T15)

var app = builder.Build();

if (args is ["migrate", ..])
{
    return await app.MigrateModulesAsync(args);
}

if (args is ["bootstrap-db", ..])
{
    return await app.BootstrapDatabaseAsync(args);
}

if (args is ["restore-module", ..])
{
    return await app.RestoreModuleAsync(args);
}

app.UseSecurityHeaders();   // nosniff, no-referrer, no framing, Permissions-Policy, HSTS (ServiceDefaults, T32)
app.UseModuleTags();   // module=<name> on request activities, also for rejected requests
app.UseExceptionHandler();
app.UseStatusCodePages();
// Ingress headers, CORS, body limit, Entra + staff token → effective user and ScopeContext (T14), rate limits.
// Every endpoint needs a signed-in caller unless it says AllowAnonymous (default deny).
app.UseApiSurface();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi().AllowAnonymous();   // /openapi/<module>.json and /openapi/host.json
}

app.MapDevelopmentIssuer();   // POST /dev/token, only with Security:DevelopmentIssuer:Enabled in Development
app.MapDefaultEndpoints();
app.MapModules();
app.MapPosBootstrap();

await app.RunAsync();
return 0;

/// <summary>Entry point; public so integration tests can start the host with <c>WebApplicationFactory</c>.</summary>
public partial class Program;

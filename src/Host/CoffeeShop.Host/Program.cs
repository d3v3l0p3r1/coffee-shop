using CoffeeShop.Barista;
using CoffeeShop.Catalog;
using CoffeeShop.Inventory;
using CoffeeShop.Loyalty;
using CoffeeShop.Messaging;
using CoffeeShop.Notifications;
using CoffeeShop.Ordering;
using CoffeeShop.Payments;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();
builder.Services.AddKafkaMessaging(builder.Configuration);

// Modules. Each one checks Modules:<Name>:Enabled itself (T05 replaces this list with AddModules).
builder.AddCatalogModule();
builder.AddOrderingModule();
builder.AddPaymentsModule();
builder.AddBaristaModule();
builder.AddInventoryModule();
builder.AddLoyaltyModule();
builder.AddNotificationsModule();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Liveness: the process is up. Readiness checks (database, Kafka) arrive with ServiceDefaults in T05.
app.MapHealthChecks("/alive", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health");

app.MapCatalogModule();
app.MapOrderingModule();
app.MapPaymentsModule();
app.MapBaristaModule();
app.MapInventoryModule();
app.MapLoyaltyModule();
app.MapNotificationsModule();

await app.RunAsync();

/// <summary>Entry point; public so integration tests can start the host with <c>WebApplicationFactory</c>.</summary>
public partial class Program;

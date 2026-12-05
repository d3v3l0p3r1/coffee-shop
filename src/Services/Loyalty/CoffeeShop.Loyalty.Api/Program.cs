using CoffeeShop.Contracts;
using CoffeeShop.Loyalty.Api;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.Configure<LoyaltyOptions>(builder.Configuration.GetSection("Loyalty"));
builder.Services.AddDbContext<LoyaltyDbContext>(o =>
    o.UseCosmos(builder.Configuration.GetConnectionString("LoyaltyDb")!, databaseName: "loyalty"));
builder.Services.AddKafkaMessaging(builder.Configuration)
    .AddEventHandler<OrderCompleted, OrderCompletedHandler>();

var app = builder.Build();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

// Creates the Cosmos database and container if missing. Safe in every environment.
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<LoyaltyDbContext>().Database.EnsureCreatedAsync();
}

app.MapHealthChecks("/health");

var loyalty = app.MapGroup("/api/loyalty");

loyalty.MapGet("/{customerId}", async (string customerId, LoyaltyDbContext db) =>
    await db.Accounts.FindAsync(customerId) is { } account ? Results.Ok(account) : Results.NotFound());

loyalty.MapPost("/{customerId}/redeem", async (string customerId, RedeemRequest request, LoyaltyDbContext db) =>
{
    if (await db.Accounts.FindAsync(customerId) is not { } account) return Results.NotFound();
    if (request.Points <= 0 || request.Points > account.Points) return Results.BadRequest("Not enough points.");

    account.Points -= request.Points;
    account.Transactions.Add(new PointsTransaction { Points = -request.Points, Reason = request.Reward });
    await db.SaveChangesAsync(); // Cosmos uses the document ETag, so a concurrent redeem fails instead of overspending.
    return Results.Ok(account);
});

app.Run();

public sealed record RedeemRequest(int Points, string Reward);

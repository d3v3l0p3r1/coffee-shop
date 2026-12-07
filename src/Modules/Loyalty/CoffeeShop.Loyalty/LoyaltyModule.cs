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

namespace CoffeeShop.Loyalty;

/// <summary>
/// Loyalty module: customer points. Phase 2 (T36), so it is switched off by default
/// (<c>Modules:Loyalty:Enabled=false</c>). Owns the <c>loyalty</c> schema.
/// </summary>
public static class LoyaltyModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "loyalty";

    /// <summary>Registers the module's services when <c>Modules:Loyalty:Enabled</c> is true (default false).</summary>
    public static IHostApplicationBuilder AddLoyaltyModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Configuration.IsModuleEnabled("Loyalty", defaultValue: false))
        {
            return builder;
        }

        builder.Services.Configure<LoyaltyOptions>(builder.Configuration.GetSection("Modules:Loyalty"));
        builder.Services.AddDbContext<LoyaltyDbContext>(o => o.UseNpgsql(
            builder.Configuration.GetConnectionString("coffeeshop"),
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Name)));
        builder.Services.AddEventHandler<OrderCompleted, OrderCompletedHandler>(Name);
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/loyalty</c>.</summary>
    public static WebApplication MapLoyaltyModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.IsModuleEnabled("Loyalty", defaultValue: false))
        {
            return app;
        }

        var loyalty = app.MapGroup($"/api/{Name}").WithTags(Name);
        loyalty.MapGet("/{customerId}", GetAccount);
        loyalty.MapPost("/{customerId}/redeem", Redeem);
        return app;
    }

    private static async Task<IResult> GetAccount(string customerId, LoyaltyDbContext db, CancellationToken ct) =>
        await db.Accounts.FindAsync([customerId], ct) is { } account ? TypedResults.Ok(account) : TypedResults.NotFound();

    private static async Task<IResult> Redeem(string customerId, RedeemRequest request, LoyaltyDbContext db, CancellationToken ct)
    {
        if (await db.Accounts.FindAsync([customerId], ct) is not { } account)
        {
            return TypedResults.NotFound();
        }

        if (request.Points <= 0 || request.Points > account.Points)
        {
            return TypedResults.BadRequest("Not enough points.");
        }

        account.Points -= request.Points;
        account.Transactions.Add(new PointsTransaction { Points = -request.Points, Reason = request.Reward });
        await db.SaveChangesAsync(ct); // xmin concurrency token: a concurrent redeem fails instead of overspending.
        return TypedResults.Ok(account);
    }
}

internal sealed record RedeemRequest(int Points, string Reward);

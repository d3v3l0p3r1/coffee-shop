using System.Text.Json.Serialization;
using CoffeeShop.Loyalty.Contracts;
using CoffeeShop.Loyalty.Features.Customers;
using CoffeeShop.Loyalty.Features.Points;
using CoffeeShop.Loyalty.Features.Rewards;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Loyalty;

/// <summary>
/// Loyalty module (T36): customer profiles (the only personal data in the system), points earned on completed orders
/// and taken back on refunds, rewards and their redemption at the counter or in the customer app. Phase 2, so switched
/// off by default (<c>Modules:Loyalty:Enabled</c>). Owns the <c>loyalty</c> schema.
/// </summary>
public sealed class LoyaltyModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "loyalty";

    string IModule.Name => Name;

    /// <inheritdoc />
    public bool EnabledByDefault => false;

    /// <inheritdoc />
    public IReadOnlyCollection<Type> ProvidedQueries => [typeof(ILoyaltyQueries)];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.Configure<LoyaltyOptions>(builder.Configuration.GetSection(LoyaltyOptions.SectionName));
        builder.AddModuleDbContext<LoyaltyDbContext>(Name);
        builder.AddModuleConsumer(Name, c => c
            .AddEventHandler<OrderCompleted, PointsHandlers>()
            .AddEventHandler<RefundIssued, PointsHandlers>()
            .AddEventHandler<OrderCreated, PointsHandlers>()
            .AddEventHandler<OrderPlaced, PointsHandlers>()
            .AddEventHandler<OrderCancelled, PointsHandlers>());
        services.AddScoped<ILoyaltyQueries, LoyaltyQueries>();
        services.AddHostedService<LoyaltyHousekeeping>();
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapCustomers();
        app.MapRewards();
    }
}

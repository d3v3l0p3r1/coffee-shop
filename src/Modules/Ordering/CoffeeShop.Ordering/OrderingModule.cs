using System.Text.Json.Serialization;
using CoffeeShop.Barista.Contracts.Events;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Features.Orders;
using CoffeeShop.Ordering.Features.Replicas;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Ordering;

/// <summary>
/// Ordering module (T18): prices orders from its own copy of the menu, computes NY sales tax, runs the order state
/// machine from events and pushes status changes to POS screens. Owns the <c>ordering</c> schema.
/// </summary>
public sealed class OrderingModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "ordering";

    string IModule.Name => Name;

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => [OrdersHub.Path];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.Configure<OrderingOptions>(builder.Configuration.GetSection(OrderingOptions.SectionName));
        builder.AddModuleDbContext<OrderingDbContext>(Name);
        services.ConfigureDbContext<OrderingDbContext>((sp, options) =>
            options.AddInterceptors(new OrderNotificationInterceptor(sp.GetRequiredService<OrderNotifications>())));
        builder.AddModuleConsumer(Name, c => c
            .AddEventHandler<MenuItemChanged, MenuItemChangedHandler>()
            .AddEventHandler<MenuItemAvailabilityChanged, MenuItemAvailabilityChangedHandler>()
            .AddEventHandler<StoreSettingsChanged, StoreSettingsChangedHandler>()
            .AddEventHandler<PaymentSucceeded, OrderStateHandlers>()
            .AddEventHandler<OrderInProgress, OrderStateHandlers>()
            .AddEventHandler<OrderReady, OrderStateHandlers>());

        services.AddSingleton<ReplicaReadiness>();
        services.AddHostedService<ReplicaBootstrap>();
        services.AddHealthChecks().AddCheck<ReplicaHealthCheck>(ReplicaHealthCheck.Name, tags: ["ready"]);
        services.AddScoped<OrderDesk>();
        services.AddSingleton<OrderingMetrics>();
        services.AddScoped<OrderNotifications>();
        services.AddHostedService<PendingOrderSweeper>();
        services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapOrders();
        app.MapHub<OrdersHub>(OrdersHub.Path).RequireAuthorization(CoffeeShopPolicies.DeviceOrManager);
    }
}

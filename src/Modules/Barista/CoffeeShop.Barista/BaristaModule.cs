using System.Text.Json.Serialization;
using CoffeeShop.Barista.Features.Tickets;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Barista;

/// <summary>
/// Barista module (T19): turns paid orders into tickets for the barista display (KDS), moves them through In progress
/// and Ready, tells the rest of the system with <c>OrderInProgress</c> / <c>OrderReady</c> and pushes changes to the
/// displays over SignalR. Owns the <c>barista</c> schema.
/// </summary>
public sealed class BaristaModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "barista";

    string IModule.Name => Name;

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => [KdsHub.Path];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var services = builder.Services;
        services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        services.Configure<BaristaOptions>(builder.Configuration.GetSection(BaristaOptions.SectionName));
        builder.AddModuleDbContext<BaristaDbContext>(Name);
        services.ConfigureDbContext<BaristaDbContext>((sp, options) =>
            options.AddInterceptors(new TicketNotificationInterceptor(sp.GetRequiredService<TicketNotifications>())));
        builder.AddModuleConsumer(Name, c => c
            .AddEventHandler<OrderPlaced, TicketHandlers>()
            .AddEventHandler<OrderCancelled, TicketHandlers>());

        services.AddScoped<TicketNotifications>();
        services.AddScoped<TicketDesk>();
        services.AddSingleton<BaristaMetrics>();
        services.AddHostedService<TicketHousekeeping>();
        services.AddSignalR().AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter()))
            // Displays notice a dead line quickly: a ping every 5 s, the client gives up after 15 s of silence (T21).
            .AddHubOptions<KdsHub>(o => o.KeepAliveInterval = KdsHub.KeepAliveInterval);
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        app.MapTickets();
        app.MapHub<KdsHub>(KdsHub.Path).RequireAuthorization(CoffeeShopPolicies.Kitchen);
    }
}

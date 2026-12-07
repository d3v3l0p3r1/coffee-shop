using System.Text.Json.Serialization;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Ordering;

/// <summary>Ordering module: order lifecycle and pricing. Owns the <c>ordering</c> schema.</summary>
public static class OrderingModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "ordering";

    /// <summary>Registers the module's services when <c>Modules:Ordering:Enabled</c> is true (default).</summary>
    public static IHostApplicationBuilder AddOrderingModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Configuration.IsModuleEnabled("Ordering"))
        {
            return builder;
        }

        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddDbContext<OrderingDbContext>(o => o.UseNpgsql(
            builder.Configuration.GetConnectionString("coffeeshop"),
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Name)));
        builder.Services
            .AddEventHandler<PaymentCompleted, PaymentCompletedHandler>(Name)
            .AddEventHandler<PaymentFailed, PaymentFailedHandler>(Name);
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/ordering</c>.</summary>
    public static WebApplication MapOrderingModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.IsModuleEnabled("Ordering"))
        {
            return app;
        }

        var orders = app.MapGroup($"/api/{Name}/orders").WithTags(Name);
        orders.MapGet("/{id:guid}", GetOrder);
        orders.MapPost("/", PlaceOrder);
        orders.MapPost("/{id:guid}/status", UpdateStatus);
        return app;
    }

    private static async Task<IResult> GetOrder(Guid id, OrderingDbContext db, CancellationToken ct) =>
        await db.Orders.FindAsync([id], ct) is { } order ? TypedResults.Ok(order) : TypedResults.NotFound();

    private static async Task<IResult> PlaceOrder(
        PlaceOrderRequest request, OrderingDbContext db, ICatalogQueries catalog, IEventPublisher events, CancellationToken ct)
    {
        if (request.Lines.Count == 0)
        {
            return TypedResults.BadRequest("An order needs at least one line.");
        }

        var order = new Order { CustomerId = request.CustomerId, StoreId = request.StoreId };
        foreach (var line in request.Lines)
        {
            // TODO(T18): price from the local menu copy instead of a query into Catalog.
            var menuItem = await catalog.GetMenuItemAsync(line.MenuItemId, ct);
            var size = menuItem?.Sizes.FirstOrDefault(s => s.Size == line.Size);
            if (menuItem is not { IsAvailable: true } || size is null || line.Quantity < 1)
            {
                return TypedResults.BadRequest($"Menu item {line.MenuItemId} ({line.Size}) is not available.");
            }

            order.Items.Add(new OrderItem { MenuItemId = menuItem.Id, Name = menuItem.Name, Size = size.Size, Quantity = line.Quantity, UnitPrice = size.Price });
        }

        db.Orders.Add(order);
        await db.SaveChangesAsync(ct);
        // TODO(T09): publish through the outbox so the save and the publish cannot diverge.
        await events.PublishAsync(order.Id.ToString(),
            new OrderPlaced(order.Id, order.CustomerId, order.StoreId, order.ToLines(), order.Total, order.Currency), ct);

        return TypedResults.Created($"/api/{Name}/orders/{order.Id}", order);
    }

    private static async Task<IResult> UpdateStatus(
        Guid id, UpdateStatusRequest request, OrderingDbContext db, IEventPublisher events, CancellationToken ct)
    {
        if (await db.Orders.FindAsync([id], ct) is not { } order)
        {
            return TypedResults.NotFound();
        }

        if (!Order.CanMove(order.Status, request.Status))
        {
            return TypedResults.Conflict($"Cannot move an order from {order.Status} to {request.Status}.");
        }

        order.Status = request.Status;
        await db.SaveChangesAsync(ct);

        if (order.Status == OrderStatus.Completed)
        {
            await events.PublishAsync(order.Id.ToString(),
                new OrderCompleted(order.Id, order.CustomerId, order.StoreId, order.ToLines(), order.Total, order.Currency), ct);
        }

        return TypedResults.NoContent();
    }
}

internal sealed record PlaceOrderLine(Guid MenuItemId, string Size, int Quantity);
internal sealed record PlaceOrderRequest(string? CustomerId, Guid StoreId, List<PlaceOrderLine> Lines);
internal sealed record UpdateStatusRequest(OrderStatus Status);

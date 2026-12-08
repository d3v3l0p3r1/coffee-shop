using System.Text.Json.Serialization;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CoffeeShop.Ordering;

/// <summary>Ordering module: order lifecycle and pricing. Owns the <c>ordering</c> schema.</summary>
public sealed class OrderingModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "ordering";

    string IModule.Name => Name;

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => ["/hubs/orders"];   // SignalR hub (T18)

    /// <inheritdoc />
    public IReadOnlyCollection<Type> RequiredQueries => [typeof(ICatalogQueries)];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.AddModuleDbContext<OrderingDbContext>(Name);
        builder.AddModuleConsumer(Name, c => c.AddEventHandler<PaymentSucceeded, PaymentSucceededHandler>());
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var orders = app.MapGroup($"/api/{Name}/orders").WithTags(Name);
        orders.MapGet("/{id:guid}", GetOrder);
        orders.MapPost("/", PlaceOrder);
        orders.MapPost("/{id:guid}/status", UpdateStatus);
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
        // TODO(T17/T18): sales tax and discounts. Until then the whole subtotal is taxable at 0 %.
        events.Publish(order.Id.ToString(), new OrderCreated(
            order.Id, order.Number, OrderChannel.Counter, ConsumptionMode.ToGo, order.CustomerId, order.ToLines(),
            Subtotal: order.Total, DiscountTotal: 0m, TaxableSubtotal: order.Total, ExemptSubtotal: 0m,
            TaxRate: 0m, TaxTotal: 0m, order.Total, order.Currency, CreatedByStaffId: null, LoyaltyRedemptionId: null)
        { StoreId = order.StoreId });
        await db.SaveChangesAsync(ct); // the order and OrderCreated commit together (outbox)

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
        if (order.Status == OrderStatus.Completed)
        {
            events.Publish(order.Id.ToString(), new OrderCompleted(
                order.Id, OrderChannel.Counter, order.CustomerId, order.ToLines(), order.Total, order.Currency, DateTimeOffset.UtcNow)
            { StoreId = order.StoreId });
        }

        await db.SaveChangesAsync(ct);

        return TypedResults.NoContent();
    }
}

internal sealed record PlaceOrderLine(Guid MenuItemId, string Size, int Quantity);
internal sealed record PlaceOrderRequest(Guid? CustomerId, Guid StoreId, List<PlaceOrderLine> Lines);
internal sealed record UpdateStatusRequest(OrderStatus Status);

using System.Text.Json.Serialization;
using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Api;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<OrderingDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("OrderingDb")));
builder.Services.AddHttpClient<CatalogClient>(c => c.BaseAddress = new Uri(builder.Configuration["Services:Catalog"]!));
builder.Services.AddKafkaMessaging(builder.Configuration)
    .AddEventHandler<PaymentCompleted, PaymentCompletedHandler>()
    .AddEventHandler<PaymentFailed, PaymentFailedHandler>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<OrderingDbContext>().Database.EnsureCreatedAsync();
}

app.MapHealthChecks("/health");

var orders = app.MapGroup("/api/orders");

orders.MapGet("/{id:guid}", async (Guid id, OrderingDbContext db) =>
    await db.Orders.FindAsync(id) is { } order ? Results.Ok(order) : Results.NotFound());

// Barista queue: paid and in-progress orders for one store, oldest first.
orders.MapGet("/queue/{storeId:guid}", async (Guid storeId, OrderingDbContext db) =>
    await db.Orders
        .Where(o => o.StoreId == storeId && (o.Status == OrderStatus.Paid || o.Status == OrderStatus.Preparing || o.Status == OrderStatus.Ready))
        .OrderBy(o => o.CreatedAt)
        .ToListAsync());

orders.MapPost("/", async (PlaceOrderRequest request, OrderingDbContext db, CatalogClient catalog, IEventPublisher events, CancellationToken ct) =>
{
    if (request.Lines.Count == 0) return Results.BadRequest("An order needs at least one line.");

    var order = new Order { CustomerId = request.CustomerId, StoreId = request.StoreId };
    foreach (var line in request.Lines)
    {
        var menuItem = await catalog.GetMenuItemAsync(line.MenuItemId, ct);
        var size = menuItem?.Sizes.FirstOrDefault(s => s.Size == line.Size);
        if (menuItem is not { IsAvailable: true } || size is null || line.Quantity < 1)
            return Results.BadRequest($"Menu item {line.MenuItemId} ({line.Size}) is not available.");

        order.Items.Add(new OrderItem { MenuItemId = menuItem.Id, Name = menuItem.Name, Size = size.Size, Quantity = line.Quantity, UnitPrice = size.Price });
    }

    db.Orders.Add(order);
    await db.SaveChangesAsync(ct);
    // TODO: use a transactional outbox so the save and the publish can't diverge.
    await events.PublishAsync(order.Id.ToString(),
        new OrderPlaced(order.Id, order.CustomerId, order.StoreId, order.ToLines(), order.Total, order.Currency), ct);

    return Results.Created($"/api/orders/{order.Id}", order);
});

orders.MapPost("/{id:guid}/status", async (Guid id, UpdateStatusRequest request, OrderingDbContext db, IEventPublisher events, CancellationToken ct) =>
{
    if (await db.Orders.FindAsync([id], ct) is not { } order) return Results.NotFound();

    var allowed = (order.Status, request.Status) switch
    {
        (OrderStatus.Paid, OrderStatus.Preparing) => true,
        (OrderStatus.Preparing, OrderStatus.Ready) => true,
        (OrderStatus.Ready, OrderStatus.Completed) => true,
        _ => false,
    };
    if (!allowed) return Results.Conflict($"Cannot move an order from {order.Status} to {request.Status}.");

    order.Status = request.Status;
    await db.SaveChangesAsync(ct);

    if (order.Status == OrderStatus.Completed)
    {
        await events.PublishAsync(order.Id.ToString(),
            new OrderCompleted(order.Id, order.CustomerId, order.StoreId, order.ToLines(), order.Total, order.Currency), ct);
    }

    return Results.NoContent();
});

app.Run();

public sealed record PlaceOrderLine(Guid MenuItemId, string Size, int Quantity);
public sealed record PlaceOrderRequest(string? CustomerId, Guid StoreId, List<PlaceOrderLine> Lines);
public sealed record UpdateStatusRequest(OrderStatus Status);

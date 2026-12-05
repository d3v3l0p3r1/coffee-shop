using System.Text.Json.Serialization;
using CoffeeShop.Contracts;
using CoffeeShop.Messaging;
using CoffeeShop.Payments.Api;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOpenApi();
builder.Services.AddHealthChecks();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddDbContext<PaymentsDbContext>(o => o.UseSqlServer(builder.Configuration.GetConnectionString("PaymentsDb")));
builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
builder.Services.AddKafkaMessaging(builder.Configuration)
    .AddEventHandler<OrderPlaced, OrderPlacedHandler>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    await using var scope = app.Services.CreateAsyncScope();
    await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Database.EnsureCreatedAsync();
}

app.MapHealthChecks("/health");

var payments = app.MapGroup("/api/payments");

payments.MapGet("/by-order/{orderId:guid}", async (Guid orderId, PaymentsDbContext db) =>
    await db.Payments.SingleOrDefaultAsync(p => p.OrderId == orderId) is { } payment ? Results.Ok(payment) : Results.NotFound());

payments.MapPost("/{id:guid}/refund", async (Guid id, PaymentsDbContext db, IPaymentGateway gateway, CancellationToken ct) =>
{
    if (await db.Payments.FindAsync([id], ct) is not { } payment) return Results.NotFound();
    if (payment.Status != PaymentStatus.Succeeded) return Results.Conflict($"Only succeeded payments can be refunded (status: {payment.Status}).");

    await gateway.RefundAsync(payment.ProviderReference!, payment.Amount, ct);
    payment.Status = PaymentStatus.Refunded;
    await db.SaveChangesAsync(ct);
    return Results.NoContent();
});

app.Run();

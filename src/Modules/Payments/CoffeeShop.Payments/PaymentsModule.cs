using System.Text.Json.Serialization;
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

namespace CoffeeShop.Payments;

/// <summary>Payments module: charges and refunds. Owns the <c>payments</c> schema.</summary>
public static class PaymentsModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "payments";

    /// <summary>Registers the module's services when <c>Modules:Payments:Enabled</c> is true (default).</summary>
    public static IHostApplicationBuilder AddPaymentsModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Configuration.IsModuleEnabled("Payments"))
        {
            return builder;
        }

        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddDbContext<PaymentsDbContext>(o => o.UseNpgsql(
            builder.Configuration.GetConnectionString("coffeeshop"),
            npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", Name)));
        builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        builder.Services.AddEventHandler<OrderPlaced, OrderPlacedHandler>(Name);
        return builder;
    }

    /// <summary>Maps the module's endpoints under <c>/api/payments</c>.</summary>
    public static WebApplication MapPaymentsModule(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (!app.Configuration.IsModuleEnabled("Payments"))
        {
            return app;
        }

        var payments = app.MapGroup($"/api/{Name}").WithTags(Name);
        payments.MapGet("/by-order/{orderId:guid}", GetByOrder);
        payments.MapPost("/{id:guid}/refund", Refund);
        return app;
    }

    private static async Task<IResult> GetByOrder(Guid orderId, PaymentsDbContext db, CancellationToken ct) =>
        await db.Payments.SingleOrDefaultAsync(p => p.OrderId == orderId, ct) is { } payment
            ? TypedResults.Ok(payment)
            : TypedResults.NotFound();

    private static async Task<IResult> Refund(Guid id, PaymentsDbContext db, IPaymentGateway gateway, CancellationToken ct)
    {
        if (await db.Payments.FindAsync([id], ct) is not { } payment)
        {
            return TypedResults.NotFound();
        }

        if (payment.Status != PaymentStatus.Succeeded)
        {
            return TypedResults.Conflict($"Only succeeded payments can be refunded (status: {payment.Status}).");
        }

        await gateway.RefundAsync(payment.ProviderReference!, payment.Amount, ct);
        payment.Status = PaymentStatus.Refunded;
        await db.SaveChangesAsync(ct);
        return TypedResults.NoContent();
    }
}

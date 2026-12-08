using System.Text.Json.Serialization;
using CoffeeShop.Messaging;
using CoffeeShop.Modularity;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments;

/// <summary>Payments module: charges and refunds. Owns the <c>payments</c> schema.</summary>
public sealed class PaymentsModule : IModule
{
    /// <summary>Module name: route prefix, schema and consumer group.</summary>
    public const string Name = "payments";

    string IModule.Name => Name;

    /// <summary>PSP webhooks: anonymous, no CORS, body up to 1 MB; the signature is checked here (T23).</summary>
    public const string WebhookPrefix = "/webhooks/psp";

    /// <inheritdoc />
    public IReadOnlyCollection<string> ExtraRoutePrefixes => [WebhookPrefix];

    /// <inheritdoc />
    public void Register(IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Configure<JsonOptions>(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var options = builder.Configuration.GetSection(PaymentsOptions.SectionName).Get<PaymentsOptions>() ?? new PaymentsOptions();
        if (options.EnableDevStub && !builder.Environment.IsDevelopment())
        {
            throw new InvalidOperationException("Payments:EnableDevStub is for Development only.");
        }

        builder.Services.Configure<PaymentsOptions>(builder.Configuration.GetSection(PaymentsOptions.SectionName));
        builder.AddModuleDbContext<PaymentsDbContext>(Name);
        builder.Services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        builder.AddModuleConsumer(Name, c => c.AddEventHandler<OrderCreated, OrderCreatedHandler>());
    }

    /// <inheritdoc />
    public void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var payments = app.MapGroup($"/api/{Name}").WithTags(Name);
        payments.MapGet("/by-order/{orderId:guid}", GetByOrder);
        payments.MapPost("/{id:guid}/refund", Refund);
        if (app.Services.GetRequiredService<IOptions<PaymentsOptions>>().Value.EnableDevStub)
        {
            app.MapDevPaymentStub();
        }

        // Route reserved and reachable without a token (T15); Stripe events and signature checks arrive with T23.
        app.MapPost($"{WebhookPrefix}/{{provider}}", (string provider) => TypedResults.Problem(
                $"Webhooks from '{provider}' are not handled yet (T23).", statusCode: StatusCodes.Status501NotImplemented))
            .AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Cors.DisableCorsAttribute())
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(1024 * 1024))
            .ExcludeFromDescription();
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

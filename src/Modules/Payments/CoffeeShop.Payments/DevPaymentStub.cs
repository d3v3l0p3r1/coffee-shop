using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments;

/// <summary>Section <c>Payments</c>.</summary>
internal sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// Development only (T20): orders are not charged on <c>OrderCreated</c>; the POS pays them with
    /// <c>POST /api/payments/dev/simulate-success</c> until card and cash payments exist (T23, T24). The host refuses to
    /// start with it outside Development.
    /// </summary>
    public bool EnableDevStub { get; set; }
}

internal sealed record SimulatePaymentRequest(Guid OrderId, PaymentMethod? Method);

/// <summary>
/// <c>POST /api/payments/dev/simulate-success</c> (Cashier; only with <see cref="PaymentsOptions.EnableDevStub"/>): pays
/// an order of the caller's store with the fake gateway and publishes a real <c>PaymentSucceeded</c>, so the phase 2
/// demo runs POS → Ordering → KDS end to end. Waits up to 5 s for <c>OrderCreated</c> to arrive over Kafka. Repeating it
/// answers the same payment.
/// </summary>
internal static class DevPaymentStub
{
    public const string Path = $"/api/{PaymentsModule.Name}/dev/simulate-success";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public static void MapDevPaymentStub(this IEndpointRouteBuilder app) =>
        app.MapPost(Path, SimulateAsync).RequireAuthorization(CoffeeShopPolicies.Cashier).WithTags(PaymentsModule.Name);

    private static async Task<IResult> SimulateAsync(
        SimulatePaymentRequest body, PaymentsDbContext db, IPaymentGateway gateway, IEventPublisher events, ICurrentStore store,
        ICurrentUser user, TimeProvider clock, CancellationToken ct)
    {
        var deadline = clock.GetUtcNow() + Wait;
        Payment? payment;
        while ((payment = await db.Payments.SingleOrDefaultAsync(p => p.OrderId == body.OrderId, ct)) is null || payment.StoreId != store.StoreId)
        {
            if (clock.GetUtcNow() >= deadline)
            {
                return TypedResults.Problem("The order has not reached Payments yet; try again.", statusCode: StatusCodes.Status404NotFound);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), clock, ct);
        }

        if (payment.Status != PaymentStatus.Pending)
        {
            return payment.Status == PaymentStatus.Succeeded
                ? TypedResults.Ok(new { payment.Id, payment.Status })
                : TypedResults.Problem($"The payment is {payment.Status}.", statusCode: StatusCodes.Status409Conflict);
        }

        var result = await gateway.ChargeAsync(payment.OrderId, payment.Amount, payment.Currency, ct);
        payment.Status = result.Succeeded ? PaymentStatus.Succeeded : PaymentStatus.Failed;
        payment.ProviderReference = result.ProviderReference;
        payment.FailureReason = result.FailureReason;
        var method = body.Method ?? PaymentMethod.Card;
        if (result.Succeeded)
        {
            events.Publish(payment.OrderId.ToString(), new PaymentSucceeded(
                payment.Id, payment.OrderId, method, AmountDue: payment.Amount, AmountCollected: payment.Amount,
                RoundingAdjustment: 0m, TipAmount: 0m, payment.Currency, payment.ProviderReference, CardBrand: null, CardLast4: null, user.StaffId)
            { StoreId = payment.StoreId });
        }
        else
        {
            events.Publish(payment.OrderId.ToString(), new PaymentFailed(payment.Id, payment.OrderId, method, PaymentFailureReason.Declined, Retryable: true)
            { StoreId = payment.StoreId });
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return TypedResults.Problem("The payment changed meanwhile; try again.", statusCode: StatusCodes.Status409Conflict);
        }

        return result.Succeeded
            ? TypedResults.Ok(new { payment.Id, payment.Status })
            : TypedResults.Problem(result.FailureReason ?? "Declined.", statusCode: StatusCodes.Status402PaymentRequired);
    }
}

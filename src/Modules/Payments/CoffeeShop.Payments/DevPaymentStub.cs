using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Payments;

internal sealed record SimulatePaymentRequest(Guid OrderId, PaymentMethod? Method);

/// <summary>
/// <c>POST /api/payments/dev/simulate-success</c> (Cashier; only with <see cref="PaymentsOptions.EnableDevStub"/>):
/// records a paid payment for an order of the caller's store without a reader and publishes a real
/// <c>PaymentSucceeded</c>. The POS uses it for cash until T24, DevSeed for its demo orders. Waits up to 5 s for
/// <c>OrderCreated</c>. Repeating it answers the same payment.
/// </summary>
internal static class DevPaymentStub
{
    public const string Path = $"/api/{PaymentsModule.Name}/dev/simulate-success";
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    public static void MapDevPaymentStub(this IEndpointRouteBuilder app) =>
        app.MapPost(Path, SimulateAsync).RequireAuthorization(CoffeeShopPolicies.Cashier).WithTags(PaymentsModule.Name);

    private static async Task<IResult> SimulateAsync(
        SimulatePaymentRequest body, PaymentsDbContext db, PaymentSettlement settlement, ICurrentStore store, ICurrentUser user, TimeProvider clock,
        CancellationToken ct)
    {
        var deadline = clock.GetUtcNow() + Wait;
        OrderSnapshot? snapshot;
        while ((snapshot = await db.OrderSnapshots.SingleOrDefaultAsync(s => s.OrderId == body.OrderId, ct)) is null)
        {
            if (clock.GetUtcNow() >= deadline)
            {
                return TypedResults.Problem("The order has not reached Payments yet; try again.", statusCode: StatusCodes.Status404NotFound);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(200), clock, ct);
        }

        if (await db.Payments.FirstOrDefaultAsync(p => p.OrderId == body.OrderId && p.Status == PaymentStatus.Succeeded, ct) is { } paid)
        {
            return TypedResults.Ok(new { paid.Id, paid.Status });
        }

        if (snapshot.Status != SnapshotStatus.Open)
        {
            return TypedResults.Problem($"The order is {snapshot.Status}.", statusCode: StatusCodes.Status409Conflict);
        }

        var id = Guid.CreateVersion7();
        var payment = new Payment
        {
            Id = id,
            StoreId = store.StoreId!.Value,
            OrderId = body.OrderId,
            Method = body.Method ?? PaymentMethod.Card,
            Status = PaymentStatus.Initiated,
            AmountDue = snapshot.Total,
            Currency = snapshot.Currency,
            PspReference = $"dev_{id:N}",
            StaffId = user.StaffId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Payments.Add(payment);
        await settlement.ApplyAsync(payment, new PspPayment(payment.PspReference, PspStatus.Succeeded, Cents.From(snapshot.Total), 0, null, null, null), null, ct);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return TypedResults.Problem("Another payment for this order is open or done; try again.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Ok(new { payment.Id, payment.Status });
    }
}

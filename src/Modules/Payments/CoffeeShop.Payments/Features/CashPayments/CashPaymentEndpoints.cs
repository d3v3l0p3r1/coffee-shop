using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace CoffeeShop.Payments.Features.CashPayments;

/// <summary>
/// Body of <c>POST /cash-payments</c>. <c>RecordedAt</c> (a manager, within <see cref="PaymentsOptions.PaperSlipWindow"/>)
/// enters a paper-slip sale from an outage at its original time; <c>DrawerSessionId</c> then picks that day's drawer.
/// </summary>
internal sealed record CashPaymentRequest(
    Guid PaymentId, Guid OrderId, decimal? AmountTendered, decimal? TipAmount, DateTimeOffset? RecordedAt, Guid? DrawerSessionId);

/// <summary>
/// Cash payments (T24). Never calls the PSP or any other system: cash works when the card flow is down. Idempotent on
/// <c>paymentId</c>.
/// </summary>
internal static class CashPaymentEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/cash-payments";

    public static void MapCashPayments(this IEndpointRouteBuilder app) =>
        app.MapPost(Path, PayAsync).RequireAuthorization(CoffeeShopPolicies.Cashier).WithTags(PaymentsModule.Name);

    private static async Task<IResult> PayAsync(
        CashPaymentRequest body, PaymentsDbContext db, PaymentSettlement settlement, ICurrentStore store, ICurrentUser user,
        StaffNames names, IOptions<PaymentsOptions> options, TimeProvider clock, HttpContext http, CancellationToken ct)
    {
        var errors = Validate(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == body.PaymentId, ct) is { } existing)
        {
            return existing.OrderId == body.OrderId && existing.Method == PaymentMethod.Cash
                ? TypedResults.Ok(PaymentResponse.From(existing))
                : TypedResults.Problem("This payment id belongs to another payment.", statusCode: StatusCodes.Status409Conflict);
        }

        var now = clock.GetUtcNow();
        if (body.RecordedAt is { } recorded)
        {
            if (!DrawerEndpoints.IsManager(user))
            {
                return TypedResults.Problem("Paper-slip sales need a manager (role or override token).", statusCode: StatusCodes.Status403Forbidden);
            }

            if (recorded > now || recorded < now - options.Value.PaperSlipWindow)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["recordedAt"] = [$"Within the last {options.Value.PaperSlipWindow.TotalHours:0} hours, not in the future."] });
            }
        }

        var snapshot = await db.OrderSnapshots.SingleOrDefaultAsync(s => s.OrderId == body.OrderId, ct);
        if (snapshot is null)
        {
            http.Response.Headers.RetryAfter = "1";
            return TypedResults.Problem("The order has not reached Payments yet; try again in a second.", statusCode: StatusCodes.Status409Conflict, type: CardPaymentEndpoints.OrderNotReady);
        }

        if (snapshot.Status != SnapshotStatus.Open)
        {
            return TypedResults.Problem(snapshot.Status == SnapshotStatus.Paid ? "The order is already paid." : $"The order is {snapshot.Status}.", statusCode: StatusCodes.Status409Conflict);
        }

        if (await db.Payments.AnyAsync(p => p.OrderId == body.OrderId && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Processing), ct))
        {
            return TypedResults.Problem("A card payment for this order is on a reader; cancel it first.", statusCode: StatusCodes.Status409Conflict);
        }

        var replica = await db.StoreReplicas.AsNoTracking().SingleOrDefaultAsync(s => s.StoreId == snapshot.StoreId, ct);
        var (due, adjustment) = CashRounding.Round(snapshot.Total, replica?.CashRoundingIncrement ?? CashRounding.DefaultIncrement);
        var tendered = body.AmountTendered!.Value;
        var tip = body.TipAmount ?? 0m;
        if (tendered < due)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["amountTendered"] = [$"At least the cash due, {due:0.00}."] });
        }

        if (tip > tendered - due)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["tipAmount"] = [$"At most the change, {tendered - due:0.00}."] });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var drawer = await FindDrawerAsync(db, user, body.DrawerSessionId, ct);
        if (drawer is not null)
        {
            await DrawerEndpoints.LockAsync(db, drawer.Id, ct);
            await db.Entry(drawer).ReloadAsync(ct); // a close may have won the lock
        }

        if (drawer is not { IsOpen: true })
        {
            return TypedResults.Problem(
                body.DrawerSessionId is null ? "Open the cash drawer on this register first." : "That drawer is closed; reopen it first.",
                statusCode: StatusCodes.Status409Conflict, type: DrawerEndpoints.DrawerClosed);
        }

        var at = body.RecordedAt?.ToUniversalTime() ?? now;
        var businessDate = body.RecordedAt is not null && replica is not null ? replica.BusinessDate(at) : snapshot.BusinessDate;
        if (await db.DayCloses.AnyAsync(d => d.BusinessDate == businessDate && d.Status == DayCloseStatus.Closed, ct))
        {
            return TypedResults.Problem(
                $"{businessDate:yyyy-MM-dd} is closed; an owner reopens the day first.", statusCode: StatusCodes.Status409Conflict, type: DayCloseEndpoints.DayClosed);
        }

        var payment = new Payment
        {
            Id = body.PaymentId,
            StoreId = snapshot.StoreId,
            OrderId = snapshot.OrderId,
            Method = PaymentMethod.Cash,
            Status = PaymentStatus.Succeeded,
            AmountDue = snapshot.Total,
            AmountCollected = due,
            RoundingAdjustment = adjustment,
            TipAmount = tip,
            Currency = snapshot.Currency,
            CashTendered = tendered,
            ChangeGiven = tendered - due - tip,
            DrawerSessionId = drawer.Id,
            StaffId = user.StaffId,
            StaffName = await names.FirstNameAsync(user.StaffId, ct),
            CreatedAt = at,
            CompletedAt = at,
        };
        db.Payments.Add(payment);
        db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            StoreId = snapshot.StoreId,
            DrawerSessionId = drawer.Id,
            Type = CashMovementType.Sale,
            Amount = due + tip,
            OrderId = snapshot.OrderId,
            PaymentId = payment.Id,
            StaffId = user.StaffId,
            At = at,
        });

        snapshot.Status = SnapshotStatus.Paid;
        snapshot.UpdatedAt = now;
        snapshot.BusinessDate = businessDate; // a paper slip belongs to the day it was sold

        await settlement.CompleteAsync(payment, ct);
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return TypedResults.Problem("Another payment for this order went through at the same time.", statusCode: StatusCodes.Status409Conflict);
        }

        return TypedResults.Created($"/api/{PaymentsModule.Name}/payments/{payment.Id}", PaymentResponse.From(payment));
    }

    private static Task<DrawerSession?> FindDrawerAsync(PaymentsDbContext db, ICurrentUser user, Guid? sessionId, CancellationToken ct) =>
        sessionId is { } id
            ? db.DrawerSessions.SingleOrDefaultAsync(s => s.Id == id, ct)
            : user.DeviceId is { } device
                ? db.DrawerSessions.SingleOrDefaultAsync(s => s.DeviceId == device && s.ClosedAt == null, ct)
                : Task.FromResult<DrawerSession?>(null);

    private static Dictionary<string, string[]> Validate(CashPaymentRequest body)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.PaymentId == Guid.Empty || body.OrderId == Guid.Empty)
        {
            errors["paymentId"] = ["paymentId and orderId are required (the POS generates the payment id, UUIDv7)."];
        }

        if (body.AmountTendered is not { } tendered || !DrawerEndpoints.IsCash(tendered, allowZero: true))
        {
            errors["amountTendered"] = ["Required, 0 or more, cents at most."];
        }

        if (body.TipAmount is { } tip && !DrawerEndpoints.IsCash(tip, allowZero: true))
        {
            errors["tipAmount"] = ["0 or more, cents at most."];
        }

        return errors;
    }
}

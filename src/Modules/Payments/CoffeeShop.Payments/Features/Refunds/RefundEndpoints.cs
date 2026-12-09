using CoffeeShop.Payments.Features.Receipts;
using System.Security.Claims;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.Refunds;

/// <summary>Refunds (T25): a manager gives back a whole order or some lines, by card through the PSP or cash from the drawer.</summary>
internal static partial class RefundEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/refunds";

    public static void MapRefunds(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name);
        group.MapPost("", RefundAsync).RequireManagerOverride();
        group.MapGet("", ListAsync).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapPost("/{id:guid}/complete", CompleteAsync).RequireManagerOverride();
    }

    /// <summary>An owner by role, or a cashier or manager with an owner's override token.</summary>
    public static bool IsOwner(ClaimsPrincipal user)
    {
        ArgumentNullException.ThrowIfNull(user);
        return CoffeeShopPolicies.Roles[CoffeeShopPolicies.Owner].Any(r => user.HasClaim(CoffeeShopClaims.Role, r))
            || user.HasClaim(CoffeeShopClaims.OverrideRole, CoffeeShopRoles.Owner);
    }

    /// <summary>
    /// Issues a refund. Idempotent on <c>refundId</c>. Card: sent to the PSP in the same transaction (a PSP error rolls it
    /// back: 502, send the same id again). Cash: paid out of this device's open drawer.
    /// </summary>
    private static async Task<IResult> RefundAsync(
        RefundRequestBody body, PaymentsDbContext db, RefundService refunds, ICurrentUser user, StaffNames names, ClaimsPrincipal principal,
        IOptions<PaymentsOptions> options, TimeProvider clock, ILoggerFactory loggers, CancellationToken ct)
    {
        var errors = Validate(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (!DrawerEndpoints.IsManager(user))
        {
            return TypedResults.Problem("Refunds need a manager (role or override token).", statusCode: StatusCodes.Status403Forbidden);
        }

        if (await db.Refunds.AsNoTracking().SingleOrDefaultAsync(r => r.Id == body.RefundId, ct) is { } existing)
        {
            return existing.OrderId == body.OrderId
                ? TypedResults.Ok(RefundResponse.From(existing))
                : TypedResults.Problem("This refund id belongs to another refund.", statusCode: StatusCodes.Status409Conflict);
        }

        var snapshot = await db.OrderSnapshots.SingleOrDefaultAsync(s => s.OrderId == body.OrderId, ct);
        var payment = snapshot is null ? null : await db.Payments.SingleOrDefaultAsync(p => p.OrderId == body.OrderId && p.Status == PaymentStatus.Succeeded, ct);
        if (snapshot is null || payment is null)
        {
            return TypedResults.Problem("This order has no payment to refund.", statusCode: StatusCodes.Status409Conflict);
        }

        var method = body.Method ?? payment.Method;
        if (method == PaymentMethod.Card && payment.Method != PaymentMethod.Card)
        {
            return TypedResults.Problem("A cash payment is refunded in cash.", statusCode: StatusCodes.Status400BadRequest);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var calculation = await refunds.CalculateAsync(payment, snapshot, body.Lines, body.RefundTip, ct);
        if (calculation.Amounts is not { } amounts)
        {
            return calculation.ErrorStatus == StatusCodes.Status400BadRequest
                ? TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["lines"] = [calculation.Error!] })
                : TypedResults.Problem(calculation.Error, statusCode: StatusCodes.Status409Conflict);
        }

        var now = clock.GetUtcNow();
        if (OwnerNeeded(payment, method, amounts, options.Value, now) is { } why && !IsOwner(principal))
        {
            return TypedResults.Problem($"{why} needs an owner (role or override token).", statusCode: StatusCodes.Status403Forbidden);
        }

        var refund = RefundService.Create(body.RefundId, payment, method, amounts, body.Lines is not null, body.Reason!.Trim(), now);
        refund.IssuedByStaffId = user.StaffId;
        refund.StaffName = await names.FirstNameAsync(user.StaffId, ct);
        refund.ApprovedByStaffId = user.OverrideStaffId ?? user.StaffId;
        db.Refunds.Add(refund);
        if (method == PaymentMethod.Cash)
        {
            var drawer = user.DeviceId is { } device
                ? await db.DrawerSessions.SingleOrDefaultAsync(s => s.DeviceId == device && s.ClosedAt == null, ct)
                : null;
            if (drawer is not null)
            {
                await DrawerEndpoints.LockAsync(db, drawer.Id, ct);
                await db.Entry(drawer).ReloadAsync(ct);
            }

            if (drawer is not { IsOpen: true })
            {
                return TypedResults.Problem("Open the cash drawer on this register first.", statusCode: StatusCodes.Status409Conflict, type: DrawerEndpoints.DrawerClosed);
            }

            await refunds.PayOutAsync(refund, drawer, user.StaffId, ct);
        }
        else
        {
            try
            {
                await refunds.SendToPspAsync(refund, payment, ct);
            }
            catch (PspException ex)
            {
                LogPspFailed(loggers.CreateLogger(typeof(RefundEndpoints)), ex, refund.Id, ex.Message);
                return TypedResults.Problem("The card processor could not be reached; nothing was refunded. Try again.", statusCode: StatusCodes.Status502BadGateway);
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return TypedResults.Created($"{Path}/{refund.Id}", RefundResponse.From(refund));
    }

    /// <summary>Refunds of an order, or every refund with a status (<c>?status=Pending</c>: cash refunds waiting for the drawer).</summary>
    private static async Task<IResult> ListAsync(Guid? orderId, RefundStatus? status, PaymentsDbContext db, CancellationToken ct)
    {
        if (orderId is null && status is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["orderId"] = ["orderId or status is required."] });
        }

        var query = db.Refunds.AsNoTracking();
        query = orderId is { } order ? query.Where(r => r.OrderId == order) : query;
        query = status is { } s ? query.Where(r => r.Status == s) : query;
        var list = await query.OrderBy(r => r.CreatedAt).Take(200).ToListAsync(ct);
        return TypedResults.Ok(list.Select(RefundResponse.From).ToList());
    }

    /// <summary>Pays a pending cash refund (from a cancelled paid order) out of this device's open drawer. Idempotent.</summary>
    private static async Task<IResult> CompleteAsync(
        Guid id, PaymentsDbContext db, RefundService refunds, ICurrentUser user, StaffNames names, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var drawer = user.DeviceId is { } device
            ? await db.DrawerSessions.SingleOrDefaultAsync(s => s.DeviceId == device && s.ClosedAt == null, ct)
            : null;
        if (drawer is not null)
        {
            await DrawerEndpoints.LockAsync(db, drawer.Id, ct);
            await db.Entry(drawer).ReloadAsync(ct);
        }

        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM refunds WHERE id = {id} FOR UPDATE", ct);
        if (await db.Refunds.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } refund)
        {
            return TypedResults.NotFound();
        }

        if (refund.Status == RefundStatus.Succeeded)
        {
            return TypedResults.Ok(RefundResponse.From(refund));
        }

        if (refund is not { Method: PaymentMethod.Cash, Status: RefundStatus.Pending })
        {
            return TypedResults.Problem("Only a pending cash refund is paid out from the drawer.", statusCode: StatusCodes.Status409Conflict);
        }

        if (drawer is not { IsOpen: true })
        {
            return TypedResults.Problem("Open the cash drawer on this register first.", statusCode: StatusCodes.Status409Conflict, type: DrawerEndpoints.DrawerClosed);
        }

        refund.ApprovedByStaffId = user.OverrideStaffId ?? user.StaffId;
        refund.StaffName ??= await names.FirstNameAsync(user.StaffId, ct);
        await refunds.PayOutAsync(refund, drawer, user.StaffId, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return TypedResults.Ok(RefundResponse.From(refund));
    }

    private static string? OwnerNeeded(Payment payment, PaymentMethod method, RefundAmounts amounts, PaymentsOptions options, DateTimeOffset now) =>
        method == PaymentMethod.Cash && payment.Method != PaymentMethod.Cash ? "A cash refund of a card payment"
        : amounts.Total > options.RefundOwnerAbove ? $"A refund over {options.RefundOwnerAbove:0.00}"
        : (payment.CompletedAt ?? payment.CreatedAt) < now - options.RefundOwnerAfter ? $"A refund after {options.RefundOwnerAfter.TotalDays:0} days"
        : null;

    private static Dictionary<string, string[]> Validate(RefundRequestBody body)
    {
        var errors = new Dictionary<string, string[]>();
        if (body.RefundId == Guid.Empty || body.OrderId == Guid.Empty)
        {
            errors["refundId"] = ["refundId and orderId are required (the POS generates the refund id, UUIDv7)."];
        }

        if (string.IsNullOrWhiteSpace(body.Reason) || body.Reason.Length > 200)
        {
            errors["reason"] = ["A reason is required (200 characters at most)."];
        }

        if (body.Lines is { } lines && (lines.Count is 0 or > 100 || lines.Any(l => l.LineId == Guid.Empty || l.Quantity <= 0)))
        {
            errors["lines"] = ["Each line needs a lineId and a quantity of 1 or more; leave lines out for a full refund."];
        }

        if (body.Method is { } method && !Enum.IsDefined(method))
        {
            errors["method"] = ["Card or Cash."];
        }

        return errors;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Refund {RefundId} could not be sent to the PSP: {Reason}")]
    private static partial void LogPspFailed(ILogger logger, Exception exception, Guid refundId, string reason);
}

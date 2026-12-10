using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Providers;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CoffeeShop.Payments.Features.CardPayments;

/// <summary>Card payments on a store's reader and the payment read API (T23).</summary>
internal static partial class CardPaymentEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}";
    public const string OrderNotReady = "https://coffeeshop/problems/order-not-ready";

    public static void MapCardPayments(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapPost("/terminal-payments", StartAsync);
        group.MapPost("/terminal-payments/{id:guid}/cancel", CancelAsync);
        group.MapGet("/payments/{id:guid}", GetAsync);
        group.MapGet("/payments", ListAsync);
    }

    /// <summary>
    /// Starts a card payment: 202 with the payment (idempotent on <c>paymentId</c>), 409 <c>order-not-ready</c> with
    /// <c>Retry-After: 1</c> while <c>OrderCreated</c> has not arrived, 409 when the order is not open or already paid.
    /// </summary>
    private static async Task<IResult> StartAsync(
        StartTerminalPaymentRequest body, PaymentsDbContext db, IPaymentProvider provider, PaymentSettlement settlement, ICurrentStore store,
        ICurrentUser user, StaffNames names, TimeProvider clock, HttpContext http, ILoggerFactory loggers, CancellationToken ct)
    {
        if (body.PaymentId == Guid.Empty || body.OrderId == Guid.Empty || body.TerminalId == Guid.Empty)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["paymentId"] = ["paymentId, orderId and terminalId are required (the POS generates the payment id, UUIDv7)."] });
        }

        var payment = await db.Payments.SingleOrDefaultAsync(p => p.Id == body.PaymentId, ct);
        if (payment is not null && payment.OrderId != body.OrderId)
        {
            return TypedResults.Problem("This payment id belongs to another order.", statusCode: StatusCodes.Status409Conflict);
        }

        if (payment is null)
        {
            var snapshot = await db.OrderSnapshots.SingleOrDefaultAsync(s => s.OrderId == body.OrderId, ct);
            if (snapshot is null)
            {
                http.Response.Headers.RetryAfter = "1";
                return TypedResults.Problem("The order has not reached Payments yet; try again in a second.", statusCode: StatusCodes.Status409Conflict, type: OrderNotReady);
            }

            if (snapshot.Status != SnapshotStatus.Open)
            {
                return TypedResults.Problem($"The order is {snapshot.Status}.", statusCode: StatusCodes.Status409Conflict);
            }

            var active = await db.Payments.Where(p => p.OrderId == body.OrderId && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.Processing || p.Status == PaymentStatus.Succeeded))
                .Select(p => (PaymentStatus?)p.Status).FirstOrDefaultAsync(ct);
            if (active == PaymentStatus.Succeeded)
            {
                return TypedResults.Problem("The order is already paid.", statusCode: StatusCodes.Status409Conflict);
            }

            if (active is PaymentStatus.Initiated or PaymentStatus.Processing)
            {
                return TypedResults.Problem("A card payment for this order is already on a reader; cancel it first.", statusCode: StatusCodes.Status409Conflict);
            }

            var terminal = await db.Terminals.SingleOrDefaultAsync(t => t.Id == body.TerminalId && t.IsActive, ct);
            if (terminal is null)
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["terminalId"] = ["No active card reader with this id in the store."] });
            }

            payment = new Payment
            {
                Id = body.PaymentId,
                StoreId = store.StoreId!.Value,
                OrderId = body.OrderId,
                Method = PaymentMethod.Card,
                Status = PaymentStatus.Initiated,
                AmountDue = snapshot.Total,
                Currency = snapshot.Currency,
                TerminalId = terminal.Id,
                PspReaderId = terminal.PspReaderId,
                StaffId = user.StaffId,
                StaffName = await names.FirstNameAsync(user.StaffId, ct),
                CreatedAt = clock.GetUtcNow(),
            };
            db.Payments.Add(payment);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                return TypedResults.Problem("Another payment for this order started at the same time.", statusCode: StatusCodes.Status409Conflict);
            }
        }

        if (payment.Status == PaymentStatus.Initiated)
        {
            // New, or a retry after a start that failed half way: the PSP idempotency key (the payment id) makes it one intent.
            try
            {
                var started = await provider.StartTerminalPaymentAsync(
                    new StartTerminalPayment(payment.Id, payment.OrderId, payment.StoreId, Cents.From(payment.AmountDue), payment.Currency, payment.PspReaderId!), ct);
                payment.PspReference = started.PspReference;
                payment.Status = PaymentStatus.Processing;
            }
            catch (PspException ex)
            {
                LogStartFailed(loggers.CreateLogger(typeof(CardPaymentEndpoints)), ex, payment.Id, ex.Message);
                settlement.Fail(payment, PaymentFailureReason.Error, retryable: true);
            }

            await db.SaveChangesAsync(ct);
        }

        return TypedResults.Accepted($"{Path}/payments/{payment.Id}", PaymentResponse.From(payment));
    }

    /// <summary>The cashier stops the payment before the customer pays. A payment that already succeeded stays paid.</summary>
    private static async Task<IResult> CancelAsync(
        Guid id, PaymentsDbContext db, IPaymentProvider provider, PaymentSettlement settlement, ILoggerFactory loggers, CancellationToken ct)
    {
        if (await db.Payments.SingleOrDefaultAsync(p => p.Id == id, ct) is not { } payment)
        {
            return TypedResults.NotFound();
        }

        if (!payment.IsOpen)
        {
            return payment.Status == PaymentStatus.Succeeded
                ? TypedResults.Problem("The payment already succeeded.", statusCode: StatusCodes.Status409Conflict)
                : TypedResults.Ok(PaymentResponse.From(payment));
        }

        // Closed first, so the webhook that the reader cancel triggers finds the payment already done.
        var onReader = payment.Status == PaymentStatus.Processing ? payment.PspReaderId : null;
        settlement.Fail(payment, PaymentFailureReason.CancelledAtTerminal, retryable: true);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A webhook settled it in the same moment: answer with what it recorded.
            var current = await db.Payments.AsNoTracking().SingleAsync(p => p.Id == id, ct);
            return current.Status == PaymentStatus.Succeeded
                ? TypedResults.Problem("The payment already succeeded.", statusCode: StatusCodes.Status409Conflict)
                : TypedResults.Ok(PaymentResponse.From(current));
        }

        if (onReader is { } reader)
        {
            try
            {
                await provider.CancelTerminalActionAsync(reader, ct);

                // The customer may have paid in the same second: the money was taken, so the success wins.
                if (payment.PspReference is { } reference
                    && await provider.GetPaymentAsync(reference, ct) is { Status: PspStatus.Succeeded } state
                    && await settlement.ApplyAsync(payment, state, null, ct))
                {
                    await db.SaveChangesAsync(ct);
                    return TypedResults.Problem("The customer paid before the cancel reached the reader.", statusCode: StatusCodes.Status409Conflict);
                }
            }
            catch (PspException ex)
            {
                LogCancelFailed(loggers.CreateLogger(typeof(CardPaymentEndpoints)), ex, payment.Id, ex.Message);
            }
        }

        return TypedResults.Ok(PaymentResponse.From(payment));
    }

    private static async Task<IResult> GetAsync(Guid id, PaymentsDbContext db, CancellationToken ct) =>
        await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct) is { } payment
            ? TypedResults.Ok(PaymentResponse.From(payment))
            : TypedResults.NotFound();

    private static async Task<IResult> ListAsync(Guid? orderId, PaymentsDbContext db, CancellationToken ct)
    {
        if (orderId is not { } order)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["orderId"] = ["orderId is required."] });
        }

        var payments = await db.Payments.AsNoTracking().Where(p => p.OrderId == order).OrderBy(p => p.CreatedAt).ToListAsync(ct);
        return TypedResults.Ok(payments.Select(PaymentResponse.From).ToList());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card payment {PaymentId} could not start on the reader: {Reason}")]
    private static partial void LogStartFailed(ILogger logger, Exception exception, Guid paymentId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Cancel of card payment {PaymentId} at the PSP failed: {Reason}")]
    private static partial void LogCancelFailed(ILogger logger, Exception exception, Guid paymentId, string reason);
}

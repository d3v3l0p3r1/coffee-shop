using System.Text.Json;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Providers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace CoffeeShop.Payments.Features.CardPayments;

/// <summary>
/// <c>POST /webhooks/psp/{provider}</c>: anonymous, no CORS, body ≤ 1 MB. The signature is checked first (400 and a log
/// line when wrong); the event is stored by id (a replay changes nothing) and applied in the same transaction. The
/// payment's (or refund's, T25) state is read from the PSP, the source of truth, not from the webhook body.
/// </summary>
internal static partial class WebhookEndpoint
{
    public static void MapPspWebhook(this IEndpointRouteBuilder app) =>
        app.MapPost($"{PaymentsModule.WebhookPrefix}/{{provider}}", ReceiveAsync)
            .AllowAnonymous()
            .WithMetadata(new Microsoft.AspNetCore.Cors.DisableCorsAttribute())
            .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(1024 * 1024))
            .ExcludeFromDescription();

    private static async Task<IResult> ReceiveAsync(
        string provider, HttpRequest request, IPaymentProvider psp, PaymentsDbContext db, PaymentSettlement settlement, RefundService refunds, TimeProvider clock,
        ILoggerFactory loggers, CancellationToken ct)
    {
        var logger = loggers.CreateLogger(typeof(WebhookEndpoint));
        if (!string.Equals(provider, psp.Name, StringComparison.OrdinalIgnoreCase))
        {
            return TypedResults.NotFound();
        }

        using var reader = new StreamReader(request.Body);
        var body = await reader.ReadToEndAsync(ct);
        PspWebhook webhook;
        try
        {
            webhook = psp.ParseAndVerifyWebhook(body, request.Headers);
        }
        catch (PspSignatureException ex)
        {
            LogBadSignature(logger, psp.Name, request.HttpContext.Connection.RemoteIpAddress?.ToString(), ex.Message);
            return TypedResults.Problem("Invalid signature.", statusCode: StatusCodes.Status400BadRequest);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var received = new PspWebhookEvent
        {
            EventId = webhook.EventId,
            Provider = psp.Name,
            Type = webhook.Type,
            ReceivedAt = clock.GetUtcNow(),

            // Ids and the type only: webhook bodies can carry card details beyond brand and last 4.
            Payload = JsonSerializer.Serialize(new { id = webhook.EventId, type = webhook.Type, pspReference = webhook.PspReference, failure = webhook.Failure?.ToString(), pspRefundId = webhook.PspRefundId }),
        };
        db.PspWebhookEvents.Add(received);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            LogDuplicate(logger, webhook.EventId);
            return TypedResults.Ok();
        }

        if (webhook.PspReference is { } reference
            && await db.Payments.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.PspReference == reference, ct) is { } payment)
        {
            PspPayment state;
            try
            {
                state = await psp.GetPaymentAsync(reference, ct);
            }
            catch (PspException ex)
            {
                // Not stored: the PSP sends it again, and the reconciliation job settles the payment meanwhile.
                LogReadFailed(logger, ex, reference, ex.Message);
                return TypedResults.Problem("The PSP could not be read; send again later.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            await settlement.ApplyAsync(payment, state, webhook.Failure, ct);
        }

        if (webhook.PspRefundId is { } pspRefundId)
        {
            PspRefund state;
            try
            {
                state = await psp.GetRefundAsync(pspRefundId, ct);
            }
            catch (PspException ex)
            {
                LogReadFailed(logger, ex, pspRefundId, ex.Message);
                return TypedResults.Problem("The PSP could not be read; send again later.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            var refund = await db.Refunds.IgnoreQueryFilters()
                .SingleOrDefaultAsync(r => r.PspRefundId == pspRefundId || (state.RefundId != null && r.Id == state.RefundId), ct);
            if (refund is not null)
            {
                await refunds.ApplyAsync(refund, state, ct);
            }
        }

        received.ProcessedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return TypedResults.Ok();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected a {Provider} webhook from {RemoteIp}: {Reason}")]
    private static partial void LogBadSignature(ILogger logger, string provider, string? remoteIp, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Webhook {EventId} was already received")]
    private static partial void LogDuplicate(ILogger logger, string eventId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read {PspReference} from the PSP: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, Exception exception, string pspReference, string reason);
}

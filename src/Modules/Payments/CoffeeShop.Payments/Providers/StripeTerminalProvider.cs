using CoffeeShop.Payments.Contracts.Events;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Stripe;
using Stripe.Terminal;

namespace CoffeeShop.Payments.Providers;

/// <summary>
/// Stripe Terminal, server-driven integration (Stripe.net): a <c>card_present</c> PaymentIntent created with the payment
/// id as idempotency key, then <c>POST /v1/terminal/readers/{id}/process_payment_intent</c>. Tipping is on the reader
/// (the location's Terminal configuration: 15/18/20 %, custom, no tip); after confirmation <c>amount</c> includes the tip
/// and <c>amount_details.tip.amount</c> holds it.
/// </summary>
internal sealed class StripeTerminalProvider(StripeClient stripe, IOptions<PspOptions> options) : IPaymentProvider
{
    public const string ProviderName = "stripe";
    private const string SignatureHeader = "Stripe-Signature";

    public string Name => ProviderName;

    public async Task<StartResult> StartTerminalPaymentAsync(StartTerminalPayment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        var key = command.PaymentId.ToString("N");
        try
        {
            var intent = await stripe.V1.PaymentIntents.CreateAsync(
                new PaymentIntentCreateOptions
                {
                    Amount = command.AmountCents,
                    Currency = command.Currency.ToLowerInvariant(),
                    AllowedPaymentMethodTypes = ["card_present"], // payment_method_types was removed in API 2026-09-30.endive
                    CaptureMethod = "automatic",
                    Metadata = new Dictionary<string, string>
                    {
                        ["paymentId"] = command.PaymentId.ToString(),
                        ["orderId"] = command.OrderId.ToString(),
                        ["storeId"] = command.StoreId.ToString(),
                    },
                },
                new RequestOptions { IdempotencyKey = $"pi-{key}" },
                cancellationToken);

            await stripe.V1.Terminal.Readers.ProcessPaymentIntentAsync(
                command.ReaderId,
                new ReaderProcessPaymentIntentOptions
                {
                    PaymentIntent = intent.Id,
                    ProcessConfig = new ReaderProcessConfigOptions { SkipTipping = false, EnableCustomerCancellation = true },
                },
                new RequestOptions { IdempotencyKey = $"process-{key}" },
                cancellationToken);
            return new StartResult(intent.Id);
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }
    }

    public async Task CancelTerminalActionAsync(string readerId, CancellationToken cancellationToken)
    {
        try
        {
            await stripe.V1.Terminal.Readers.CancelActionAsync(readerId, new ReaderCancelActionOptions(), cancellationToken: cancellationToken);
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }
    }

    public async Task<PspPayment> GetPaymentAsync(string pspReference, CancellationToken cancellationToken)
    {
        PaymentIntent intent;
        try
        {
            intent = await stripe.V1.PaymentIntents.GetAsync(pspReference, new PaymentIntentGetOptions { Expand = ["latest_charge"] }, cancellationToken: cancellationToken);
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }

        return Map(intent);
    }

    public async Task<PspRefund> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            var refund = await stripe.V1.Refunds.CreateAsync(
                new RefundCreateOptions
                {
                    PaymentIntent = request.PspReference,
                    Amount = request.AmountCents,
                    Metadata = new Dictionary<string, string> { ["refund_id"] = request.RefundId.ToString() },
                },
                new RequestOptions { IdempotencyKey = $"refund-{request.RefundId:N}" },
                cancellationToken);
            return Map(refund);
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }
    }

    /// <summary>
    /// Succeeded, captured card charges created in the window, with their PaymentIntent (for its id and our
    /// <c>storeId</c> metadata). Amounts include the on-reader tip.
    /// </summary>
    public async Task<IReadOnlyList<PspCharge>> ListChargesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        var charges = new List<PspCharge>();
        try
        {
            var list = new ChargeListOptions
            {
                Created = new DateRangeOptions { GreaterThanOrEqual = from.UtcDateTime, LessThan = to.UtcDateTime },
                Limit = 100,
                Expand = ["data.payment_intent"],
            };
            await foreach (var charge in stripe.V1.Charges.ListAutoPagingAsync(list, cancellationToken: cancellationToken))
            {
                if (charge is { Status: "succeeded", Captured: true, PaymentIntentId: { } intentId })
                {
                    var store = charge.PaymentIntent?.Metadata?.GetValueOrDefault("storeId");
                    charges.Add(new PspCharge(intentId, charge.Amount, Guid.TryParse(store, out var storeId) ? storeId : null, charge.Created));
                }
            }
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }

        return charges;
    }

    public async Task<PspRefund> GetRefundAsync(string pspRefundId, CancellationToken cancellationToken)
    {
        try
        {
            return Map(await stripe.V1.Refunds.GetAsync(pspRefundId, cancellationToken: cancellationToken));
        }
        catch (StripeException ex)
        {
            throw new PspException(Describe(ex), ex);
        }
    }

    /// <summary>Refund statuses: pending, requires_action, succeeded, failed, canceled.</summary>
    internal static PspRefund Map(Refund refund)
    {
        Guid? ours = refund.Metadata?.TryGetValue("refund_id", out var value) == true && Guid.TryParse(value, out var id) ? id : null;
        return refund.Status switch
        {
            "succeeded" => new PspRefund(refund.Id, PspRefundStatus.Succeeded, null, ours),
            "failed" or "canceled" => new PspRefund(refund.Id, PspRefundStatus.Failed, refund.FailureReason ?? refund.Status, ours),
            _ => new PspRefund(refund.Id, PspRefundStatus.Pending, null, ours),
        };
    }

    internal static PspPayment Map(PaymentIntent intent)
    {
        var details = intent.LatestCharge?.PaymentMethodDetails;
        var brand = details?.CardPresent?.Brand ?? details?.InteracPresent?.Brand;
        var last4 = details?.CardPresent?.Last4 ?? details?.InteracPresent?.Last4;
        var tip = intent.AmountDetails?.Tip?.Amount ?? 0;
        return intent.Status switch
        {
            "succeeded" => new PspPayment(intent.Id, PspStatus.Succeeded, intent.AmountReceived > 0 ? intent.AmountReceived : intent.Amount, tip, brand, last4, null),
            "canceled" => new PspPayment(intent.Id, PspStatus.Canceled, intent.Amount, 0, null, null, PaymentFailureReason.CancelledAtTerminal),
            "requires_payment_method" when intent.LastPaymentError is { } error =>
                new PspPayment(intent.Id, PspStatus.Failed, intent.Amount, 0, null, null, Reason(error)),
            _ => new PspPayment(intent.Id, PspStatus.Pending, intent.Amount, 0, null, null, null),
        };
    }

    public PspWebhook ParseAndVerifyWebhook(string body, IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var secret = options.Value.Stripe.WebhookSecret;
        if (string.IsNullOrEmpty(secret))
        {
            throw new PspSignatureException("No Stripe webhook secret is configured.");
        }

        Event stripeEvent;
        try
        {
            stripeEvent = EventUtility.ConstructEvent(
                body, headers[SignatureHeader].ToString(), secret,
                tolerance: (long)options.Value.Stripe.WebhookTolerance.TotalSeconds, throwOnApiVersionMismatch: false);
        }
        catch (StripeException ex)
        {
            throw new PspSignatureException("The Stripe signature is missing or wrong.", ex);
        }

        return stripeEvent.Data?.Object switch
        {
            PaymentIntent intent when stripeEvent.Type is EventTypes.PaymentIntentSucceeded or EventTypes.PaymentIntentPaymentFailed or EventTypes.PaymentIntentCanceled =>
                new PspWebhook(stripeEvent.Id, stripeEvent.Type, intent.Id, null),
            Reader reader when stripeEvent.Type is EventTypes.TerminalReaderActionSucceeded or EventTypes.TerminalReaderActionFailed =>
                new PspWebhook(
                    stripeEvent.Id, stripeEvent.Type, reader.Action?.ProcessPaymentIntent?.PaymentIntentId,
                    stripeEvent.Type == EventTypes.TerminalReaderActionFailed ? ReaderFailure(reader.Action?.FailureCode) : null),
            Refund refund when stripeEvent.Type is "refund.created" or "refund.updated" or "refund.failed" or "charge.refund.updated" =>
                new PspWebhook(stripeEvent.Id, stripeEvent.Type, null, null, refund.Id),
            _ => new PspWebhook(stripeEvent.Id, stripeEvent.Type, null, null),
        };
    }

    private static PaymentFailureReason Reason(StripeError error) =>
        error.Type == "card_error" ? PaymentFailureReason.Declined : PaymentFailureReason.Error;

    // Reader action failure codes (Stripe docs, terminal readers): a cancel on the reader or by the customer, a timeout
    // waiting for the card, or a decline.
    private static PaymentFailureReason ReaderFailure(string? code) => code switch
    {
        "card_declined" or "card_error" or "insufficient_funds" or "expired_card" or "incorrect_pin" => PaymentFailureReason.Declined,
        "customer_canceled" or "canceled" or "terminal_canceled" => PaymentFailureReason.CancelledAtTerminal,
        "reader_timeout" or "timeout" => PaymentFailureReason.Timeout,
        _ => PaymentFailureReason.Error,
    };

    // Stripe's message and code, never request data.
    private static string Describe(StripeException ex) =>
        FormattableString.Invariant($"Stripe {(int)ex.HttpStatusCode}: {ex.StripeError?.Code ?? "error"} {ex.StripeError?.Message ?? ex.Message}").Trim();
}

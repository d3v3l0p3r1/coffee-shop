using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Payments.Providers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Stripe;

namespace CoffeeShop.Payments.Tests;

/// <summary>Unit tests of the PSP layer: amounts in cents, Stripe webhook signatures and event mapping, business dates.</summary>
public sealed class ProviderTests
{
    private const string Secret = "whsec_test_secret";

    [Theory]
    [InlineData("9.80", 980)]
    [InlineData("0.01", 1)]
    [InlineData("1234.50", 123450)]
    public void Amounts_convert_to_cents_and_back(string amount, long cents)
    {
        var value = decimal.Parse(amount, CultureInfo.InvariantCulture);

        Assert.Equal(cents, Cents.From(value));
        Assert.Equal(value, Cents.ToAmount(cents));
    }

    [Fact]
    public void An_amount_with_more_than_two_decimals_is_refused() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => Cents.From(1.005m));

    [Fact]
    public void A_signed_Stripe_payment_event_names_the_payment_intent()
    {
        var body = Event("evt_1", "payment_intent.succeeded", """{ "id": "pi_123", "object": "payment_intent", "amount": 1180, "status": "succeeded" }""");

        var webhook = Provider().ParseAndVerifyWebhook(body, Signed(body));

        Assert.Equal(("evt_1", "payment_intent.succeeded", "pi_123", (PaymentFailureReason?)null), (webhook.EventId, webhook.Type, webhook.PspReference, webhook.Failure));
    }

    [Fact]
    public void A_signed_Stripe_refund_event_names_the_refund()
    {
        var body = Event("evt_3", "refund.updated", """{ "id": "re_789", "object": "refund", "amount": 653, "status": "succeeded", "payment_intent": "pi_123" }""");

        var webhook = Provider().ParseAndVerifyWebhook(body, Signed(body));

        Assert.Equal(("refund.updated", "re_789", (string?)null), (webhook.Type, webhook.PspRefundId, webhook.PspReference));
    }

    [Theory]
    [InlineData("succeeded", "Succeeded")]
    [InlineData("pending", "Pending")]
    [InlineData("requires_action", "Pending")]
    [InlineData("failed", "Failed")]
    [InlineData("canceled", "Failed")]
    public void Refund_states_map_and_carry_our_refund_id(string status, string expected)
    {
        var ours = Guid.CreateVersion7();
        var refund = new Refund { Id = "re_1", Status = status, Metadata = new Dictionary<string, string> { ["refund_id"] = ours.ToString() } };

        var mapped = StripeTerminalProvider.Map(refund);

        Assert.Equal(("re_1", expected, ours), (mapped.PspRefundId, mapped.Status.ToString(), mapped.RefundId));
    }

    [Fact]
    public void A_failed_reader_action_carries_the_reason()
    {
        var body = Event("evt_2", "terminal.reader.action_failed", """
            { "id": "tmr_1", "object": "terminal.reader",
              "action": { "type": "process_payment_intent", "status": "failed", "failure_code": "card_declined",
                          "process_payment_intent": { "payment_intent": "pi_456" } } }
            """);

        var webhook = Provider().ParseAndVerifyWebhook(body, Signed(body));

        Assert.Equal(("pi_456", PaymentFailureReason.Declined), (webhook.PspReference, webhook.Failure));
    }

    [Fact]
    public void A_wrong_or_old_Stripe_signature_is_refused()
    {
        var body = Event("evt_3", "payment_intent.succeeded", """{ "id": "pi_1", "object": "payment_intent" }""");

        Assert.Throws<PspSignatureException>(() => Provider().ParseAndVerifyWebhook(body, Signed(body, secret: "whsec_other")));
        Assert.Throws<PspSignatureException>(() => Provider().ParseAndVerifyWebhook(body, Signed(body, age: TimeSpan.FromMinutes(10))));
        Assert.Throws<PspSignatureException>(() => Provider().ParseAndVerifyWebhook(body, new HeaderDictionary()));
    }

    [Fact]
    public void A_succeeded_intent_maps_the_tip_and_the_card()
    {
        var intent = new PaymentIntent
        {
            Id = "pi_9",
            Status = "succeeded",
            Amount = 1180,
            AmountReceived = 1180,
            AmountDetails = new PaymentIntentAmountDetails { Tip = new PaymentIntentAmountDetailsTip { Amount = 180 } },
            LatestCharge = new Charge
            {
                PaymentMethodDetails = new ChargePaymentMethodDetails { CardPresent = new ChargePaymentMethodDetailsCardPresent { Brand = "mastercard", Last4 = "4444" } },
            },
        };

        var payment = StripeTerminalProvider.Map(intent);

        Assert.Equal((PspStatus.Succeeded, 1180L, 180L, "mastercard", "4444"), (payment.Status, payment.AmountCents, payment.TipCents, payment.CardBrand, payment.CardLast4));
    }

    [Theory]
    [InlineData("requires_payment_method", "card_error", "Failed", PaymentFailureReason.Declined)]
    [InlineData("requires_payment_method", "api_error", "Failed", PaymentFailureReason.Error)]
    [InlineData("canceled", null, "Canceled", PaymentFailureReason.CancelledAtTerminal)]
    [InlineData("requires_payment_method", null, "Pending", null)]
    [InlineData("processing", null, "Pending", null)]
    public void Other_intent_states_map_to_failed_cancelled_or_pending(string status, string? errorType, string expected, PaymentFailureReason? reason)
    {
        var intent = new PaymentIntent { Id = "pi_x", Status = status, Amount = 500, LastPaymentError = errorType is null ? null : new StripeError { Type = errorType } };

        var payment = StripeTerminalProvider.Map(intent);

        Assert.Equal((expected, reason), (payment.Status.ToString(), payment.FailureReason));
    }

    [Fact]
    public void The_business_date_follows_the_store_time_zone_and_day_start()
    {
        var at = new DateTimeOffset(2026, 12, 9, 7, 30, 0, TimeSpan.Zero); // 02:30 in New York

        Assert.Equal(new DateOnly(2026, 12, 9), StoreReplica.BusinessDateOf(at, "America/New_York", new TimeOnly(0, 0)));
        Assert.Equal(new DateOnly(2026, 12, 8), StoreReplica.BusinessDateOf(at, "America/New_York", new TimeOnly(4, 0)));
    }

    private static StripeTerminalProvider Provider() =>
        new(new StripeClient("sk_test_unused"), Options.Create(new PspOptions { Stripe = new() { WebhookSecret = Secret } }));

    private static string Event(string id, string type, string obj) =>
        $$"""{ "id": "{{id}}", "object": "event", "type": "{{type}}", "api_version": "{{StripeConfiguration.ApiVersion}}", "created": 1, "livemode": false, "data": { "object": {{obj}} } }""";

    // Stripe's scheme: Stripe-Signature: t=<unix time>,v1=<hex HMAC-SHA256 of "<t>.<body>">.
    private static HeaderDictionary Signed(string body, string secret = Secret, TimeSpan? age = null)
    {
        var t = (DateTimeOffset.UtcNow - (age ?? TimeSpan.Zero)).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var mac = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{t}.{body}")));
        return new HeaderDictionary { ["Stripe-Signature"] = $"t={t},v1={mac}" };
    }
}

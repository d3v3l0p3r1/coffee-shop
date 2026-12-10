using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CoffeeShop.Payments.Contracts.Events;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Providers;

/// <summary>
/// A pretend PSP and reader for local runs, tests and the Azure environment before go-live (R7). The "customer" taps
/// <see cref="PspOptions.FakeOptions.TapDelay"/> after the start, then the fake posts a signed webhook to
/// <c>/webhooks/psp/fake</c> like Stripe would. Magic totals (the cents): <c>.13</c> is declined, <c>.14</c> never
/// answers (the 90 s timeout), <c>.18</c> adds an 18 % tip; everything else is paid with no tip by a Visa ending 4242.
/// Refunds (T25) succeed after the same delay; a refund whose cents are <c>.13</c> fails.
/// </summary>
internal sealed partial class FakePaymentProvider(
    IOptions<PspOptions> options, IHttpClientFactory http, IServer server, TimeProvider clock, ILogger<FakePaymentProvider> logger) : IPaymentProvider
{
    public const string ProviderName = "fake";
    public const string HttpClientName = "payments-fake-psp";
    public const string SignatureHeader = "Fake-Signature";

    private readonly ConcurrentDictionary<string, FakeIntent> _intents = new();
    private readonly ConcurrentDictionary<string, FakeRefund> _refunds = new();
    private readonly ConcurrentDictionary<string, PspCharge> _extraCharges = new();
    private readonly byte[] _secret = options.Value.Fake.WebhookSecret is { Length: > 0 } configured
        ? Encoding.UTF8.GetBytes(configured)
        : RandomNumberGenerator.GetBytes(32);

    public string Name => ProviderName;

    /// <summary>Tests: every call fails as if the PSP were down.</summary>
    internal bool Unavailable { get; set; }

    public Task<StartResult> StartTerminalPaymentAsync(StartTerminalPayment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ThrowIfUnavailable();
        var reference = $"pi_fake_{command.PaymentId:N}";
        var created = false;
        var intent = _intents.GetOrAdd(reference, _ =>
        {
            created = true;
            return new FakeIntent(reference, command.ReaderId, command.AmountCents, command.StoreId, clock);
        });
        if (created)
        {
            _ = Task.Run(() => TapAsync(intent), CancellationToken.None);
        }

        return Task.FromResult(new StartResult(intent.Reference));
    }

    public Task CancelTerminalActionAsync(string readerId, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        foreach (var intent in _intents.Values.Where(i => i.ReaderId == readerId))
        {
            if (intent.TrySettle(PspStatus.Canceled, 0, PaymentFailureReason.CancelledAtTerminal))
            {
                _ = Task.Run(() => PostAsync(intent.Reference, "payment_intent.canceled"), CancellationToken.None);
            }
        }

        return Task.CompletedTask;
    }

    public Task<PspPayment> GetPaymentAsync(string pspReference, CancellationToken cancellationToken) =>
        Unavailable ? throw new PspException("Fake PSP: unavailable.")
        : _intents.TryGetValue(pspReference, out var intent)
            ? Task.FromResult(intent.ToPayment())
            : throw new PspException($"Fake PSP: no payment {pspReference}.");

    /// <summary>
    /// The refund is pending, then after the configured tap delay it succeeds and a <c>refund.updated</c>
    /// webhook follows. Magic: an amount ending in .13 fails (<c>refund.failed</c>). Idempotent on the refund id.
    /// </summary>
    public Task<PspRefund> RefundAsync(RefundRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ThrowIfUnavailable();
        if (!_intents.TryGetValue(request.PspReference, out var intent) || intent.Status != PspStatus.Succeeded)
        {
            throw new PspException($"Fake PSP: payment {request.PspReference} is not paid.");
        }

        var id = $"re_fake_{request.RefundId:N}";
        var created = false;
        var refund = _refunds.GetOrAdd(id, _ =>
        {
            created = true;
            return new FakeRefund(id, request.RefundId, request.PspReference, request.AmountCents);
        });
        if (created)
        {
            _ = Task.Run(() => SettleRefundAsync(refund), CancellationToken.None);
        }

        return Task.FromResult(refund.ToRefund());
    }

    public Task<PspRefund> GetRefundAsync(string pspRefundId, CancellationToken cancellationToken) =>
        Unavailable ? throw new PspException("Fake PSP: unavailable.")
        : _refunds.TryGetValue(pspRefundId, out var refund)
            ? Task.FromResult(refund.ToRefund())
            : throw new PspException($"Fake PSP: no refund {pspRefundId}.");

    private async Task SettleRefundAsync(FakeRefund refund)
    {
        try
        {
            await Task.Delay(options.Value.Fake.TapDelay, TimeProvider.System);
            var failed = refund.AmountCents % 100 == 13;
            refund.Status = failed ? PspRefundStatus.Failed : PspRefundStatus.Succeeded;
            await PostAsync(refund.PaymentReference, failed ? "refund.failed" : "refund.updated", refund.Id);
        }
        catch (Exception ex)
        {
            LogTapFailed(logger, ex, refund.Id);
        }
    }

    /// <summary>The fake's succeeded payments charged in the window (by the app's clock), and any charge a test added.</summary>
    public Task<IReadOnlyList<PspCharge>> ListChargesAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken)
    {
        ThrowIfUnavailable();
        IReadOnlyList<PspCharge> charges =
        [
            .. _intents.Values.Select(i => i.ToCharge()).OfType<PspCharge>().Where(c => !_extraCharges.ContainsKey(c.PspReference)),
            .. _extraCharges.Values,
        ];
        return Task.FromResult<IReadOnlyList<PspCharge>>([.. charges.Where(c => c.At >= from && c.At < to)]);
    }

    /// <summary>Tests: a charge the PSP reports (a new one, or another amount for one of ours) to force a mismatch.</summary>
    internal void AddCharge(PspCharge charge) => _extraCharges[charge.PspReference] = charge;

    private void ThrowIfUnavailable()
    {
        if (Unavailable)
        {
            throw new PspException("Fake PSP: unavailable.");
        }
    }

    public PspWebhook ParseAndVerifyWebhook(string body, IHeaderDictionary headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        var signature = headers[SignatureHeader].ToString();
        var expected = Sign(body);
        if (signature.Length != expected.Length
            || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(signature), Encoding.ASCII.GetBytes(expected)))
        {
            throw new PspSignatureException("The fake PSP signature is missing or wrong.");
        }

        var message = JsonSerializer.Deserialize<FakeWebhook>(body, JsonSerializerOptions.Web)
            ?? throw new PspSignatureException("Empty webhook.");
        return message.RefundId is { } refundId
            ? new PspWebhook(message.Id, message.Type, null, null, refundId)
            : new PspWebhook(message.Id, message.Type, message.PspReference, null);
    }

    /// <summary>A signed body as the fake PSP sends it (tests use it to replay and forge webhooks).</summary>
    internal (string Body, string Signature) CreateWebhook(string eventId, string type, string pspReference, string? refundId = null)
    {
        var body = JsonSerializer.Serialize(new FakeWebhook(eventId, type, pspReference, refundId), JsonSerializerOptions.Web);
        return (body, Sign(body));
    }

    /// <summary>Tests: settles a payment without a webhook (a lost webhook).</summary>
    internal bool TrySettleSilently(string pspReference, PspStatus status) =>
        _intents.TryGetValue(pspReference, out var intent) && intent.TrySettle(status, 0, status == PspStatus.Failed ? PaymentFailureReason.Declined : null);

    /// <summary>Tests: the readers a payment was started on, newest last.</summary>
    internal IReadOnlyList<string> StartedOn(string readerId) =>
        [.. _intents.Values.Where(i => i.ReaderId == readerId).Select(i => i.Reference)];

    private string Sign(string body) => Convert.ToHexStringLower(HMACSHA256.HashData(_secret, Encoding.UTF8.GetBytes(body)));

    private async Task TapAsync(FakeIntent intent)
    {
        try
        {
            // A person taps: real time, also when the app runs on a test clock.
            await Task.Delay(options.Value.Fake.TapDelay, TimeProvider.System);
            var cents = intent.AmountCents % 100;
            var settled = cents switch
            {
                13 => intent.TrySettle(PspStatus.Failed, 0, PaymentFailureReason.Declined),
                14 => false, // the customer walks away: no answer until the timeout cancels it
                18 => intent.TrySettle(PspStatus.Succeeded, (long)Math.Round(intent.AmountCents * 0.18m, MidpointRounding.AwayFromZero), null),
                _ => intent.TrySettle(PspStatus.Succeeded, 0, null),
            };
            if (settled)
            {
                await PostAsync(intent.Reference, intent.Status == PspStatus.Succeeded ? "payment_intent.succeeded" : "payment_intent.payment_failed");
            }
        }
        catch (Exception ex)
        {
            LogTapFailed(logger, ex, intent.Reference);
        }
    }

    private async Task PostAsync(string reference, string type, string? refundId = null)
    {
        try
        {
            var (body, signature) = CreateWebhook($"evt_fake_{Guid.CreateVersion7():N}", type, reference, refundId);
            using var client = http.CreateClient(HttpClientName);
            using var request = new HttpRequestMessage(HttpMethod.Post, WebhookUrl()) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            request.Headers.Add(SignatureHeader, signature);
            using var response = await client.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                LogWebhookRefused(logger, type, reference, (int)response.StatusCode);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            // Lost like a real webhook can be: the reconciliation job settles the payment.
            LogWebhookLost(logger, ex, type, reference);
        }
    }

    private Uri WebhookUrl()
    {
        if (options.Value.Fake.WebhookUrl is { } configured)
        {
            return configured;
        }

        // This host's own address; a wildcard binding (http://+:8080, http://[::]:8080) is reached on localhost.
        var address = server.Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault() ?? "http://localhost";
        var builder = new UriBuilder(address.Replace("://+", "://localhost", StringComparison.Ordinal).Replace("://*", "://localhost", StringComparison.Ordinal).Replace("://[::]", "://localhost", StringComparison.Ordinal).Replace("://0.0.0.0", "://localhost", StringComparison.Ordinal))
        {
            Path = $"{PaymentsModule.WebhookPrefix}/{ProviderName}",
        };
        return builder.Uri;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fake PSP: the tap for {PspReference} failed")]
    private static partial void LogTapFailed(ILogger logger, Exception exception, string pspReference);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fake PSP: webhook {Type} for {PspReference} answered {Status}")]
    private static partial void LogWebhookRefused(ILogger logger, string type, string pspReference, int status);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Fake PSP: webhook {Type} for {PspReference} was not delivered")]
    private static partial void LogWebhookLost(ILogger logger, Exception exception, string type, string pspReference);

    private sealed record FakeWebhook(string Id, string Type, string PspReference, string? RefundId = null);

    private sealed class FakeRefund(string id, Guid refundId, string paymentReference, long amountCents)
    {
        public string Id => id;

        public string PaymentReference => paymentReference;

        public long AmountCents => amountCents;

        public volatile PspRefundStatus Status = PspRefundStatus.Pending;

        public PspRefund ToRefund() => new(id, Status, Status == PspRefundStatus.Failed ? "declined by the fake bank" : null, refundId);
    }

    private sealed class FakeIntent(string reference, string readerId, long amountCents, Guid storeId, TimeProvider clock)
    {
        private readonly Lock _gate = new();
        private long _tipCents;
        private PaymentFailureReason? _failure;
        private DateTimeOffset _settledAt;

        public string Reference => reference;

        public string ReaderId => readerId;

        public long AmountCents => amountCents;

        public PspStatus Status { get; private set; } = PspStatus.Pending;

        public bool TrySettle(PspStatus status, long tipCents, PaymentFailureReason? failure)
        {
            lock (_gate)
            {
                if (Status != PspStatus.Pending)
                {
                    return false;
                }

                Status = status;
                _tipCents = tipCents;
                _failure = failure;
                _settledAt = clock.GetUtcNow();
                return true;
            }
        }

        public PspCharge? ToCharge()
        {
            lock (_gate)
            {
                return Status == PspStatus.Succeeded ? new PspCharge(reference, amountCents + _tipCents, storeId, _settledAt) : null;
            }
        }

        public PspPayment ToPayment()
        {
            lock (_gate)
            {
                return Status == PspStatus.Succeeded
                    ? new PspPayment(reference, Status, amountCents + _tipCents, _tipCents, "visa", "4242", null)
                    : new PspPayment(reference, Status, amountCents, 0, null, null, _failure);
            }
        }
    }
}

using System.Diagnostics.Metrics;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.DayClose;

namespace CoffeeShop.Payments;

/// <summary>
/// Meter <c>CoffeeShop.Payments</c> (T31), for the dashboard and the alerts:
/// <list type="bullet">
/// <item><c>payments.succeeded</c> and <c>payments.failed</c> (tag <c>method</c>; failed also <c>reason</c>). A payment
/// cancelled at the POS or by an order cancel is not a failure and is not counted.</item>
/// <item><c>payments.refunds_failed</c>: the PSP refused or gave up a card refund (T25).</item>
/// <item><c>payments.reconciliation_mismatches</c>: a day closed with card totals that differ from the PSP (T27).</item>
/// </list>
/// Recorded when the change is made, in the request's transaction; a rollback after that is rare enough to ignore.
/// </summary>
internal sealed class PaymentsMetrics
{
    public const string MeterName = "CoffeeShop.Payments";

    private readonly Counter<long> _succeeded;
    private readonly Counter<long> _failed;
    private readonly Counter<long> _refundsFailed;
    private readonly Counter<long> _mismatches;

    public PaymentsMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(MeterName);
        _succeeded = meter.CreateCounter<long>("payments.succeeded", description: "Payments that succeeded");
        _failed = meter.CreateCounter<long>("payments.failed", description: "Payments that failed (not counting cancels)");
        _refundsFailed = meter.CreateCounter<long>("payments.refunds_failed", description: "Card refunds the PSP failed");
        _mismatches = meter.CreateCounter<long>("payments.reconciliation_mismatches", description: "Days closed with card totals that differ from the PSP");
    }

    public void Succeeded(Payment payment) =>
        _succeeded.Add(1, new KeyValuePair<string, object?>("method", payment.Method.ToString()));

    public void Failed(Payment payment, PaymentFailureReason reason)
    {
        if (reason != PaymentFailureReason.CancelledAtTerminal)
        {
            _failed.Add(1, new KeyValuePair<string, object?>("method", payment.Method.ToString()), new KeyValuePair<string, object?>("reason", reason.ToString()));
        }
    }

    public void RefundFailed() => _refundsFailed.Add(1);

    public void Closed(ZReport report)
    {
        if (report.Psp is { Checked: true } psp && (psp.Difference != 0 || psp.Unmatched.Count > 0))
        {
            _mismatches.Add(1);
        }
    }
}

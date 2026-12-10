using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Drawers;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Refunds;
using CoffeeShop.Payments.Providers;

namespace CoffeeShop.Payments.Features.DayClose;

/// <summary>Everything the Z report of one day is computed from (loaded by <see cref="DayCloseService"/>).</summary>
internal sealed record ZReportInput(
    Guid StoreId,
    string? StoreName,
    DateOnly BusinessDate,
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    string Currency,
    IReadOnlyList<OrderSnapshot> Orders,
    IReadOnlyList<Payment> Payments,
    IReadOnlyList<Refund> Refunds,
    IReadOnlyDictionary<Guid, Payment> RefundedPayments,
    int PendingRefunds,
    IReadOnlyList<(DrawerSession Session, IReadOnlyList<CashMovement> Movements)> Drawers,
    IReadOnlyDictionary<Guid, string> StaffNames);

/// <summary>Pure Z report arithmetic (T27): the golden test runs it on a hand-calculated day.</summary>
internal static class ZReportBuilder
{
    public const string NoStaff = "(no staff)";

    /// <summary>The report; <c>input.Payments</c> are the payments of the orders (only succeeded ones count).</summary>
    public static ZReport Build(ZReportInput input, int version, DateTimeOffset generatedAt, ZPsp psp)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(psp);
        var paid = input.Payments.Where(p => p.Status == PaymentStatus.Succeeded).ToDictionary(p => p.OrderId);
        var sold = input.Orders.Where(o => paid.ContainsKey(o.OrderId)).ToList();
        var sales = new ZSales(
            sold.Count,
            sold.Sum(o => o.Subtotal),
            sold.Sum(o => o.DiscountTotal),
            sold.Sum(o => o.TaxableSubtotal + o.ExemptSubtotal),
            sold.Sum(o => o.TaxableSubtotal),
            sold.Sum(o => o.ExemptSubtotal),
            sold.Sum(o => o.TaxTotal),
            sold.Sum(o => o.Total),
            Categories(sold));

        var payments = paid.Values.ToList();
        var byMethod = Methods(payments, p => p.Method, p => p.AmountCollected, p => p.TipAmount);
        var paymentSection = new ZPayments(
            byMethod,
            payments.Where(p => p.Method == PaymentMethod.Card).Sum(p => p.AmountCollected + p.TipAmount),
            payments.Where(p => p.Method == PaymentMethod.Cash).Sum(p => p.AmountCollected),
            payments.Sum(p => p.RoundingAdjustment));

        var refunds = input.Refunds.Where(r => r.Status == RefundStatus.Succeeded).ToList();
        var refundSection = new ZRefunds(
            refunds.Count,
            refunds.Sum(r => r.Amount),
            refunds.Sum(r => r.TaxRefunded),
            refunds.Sum(r => r.TipRefunded),
            refunds.Sum(r => r.Amount + r.TipRefunded),
            Methods(refunds, r => r.Method, r => r.Amount, r => r.TipRefunded),
            input.PendingRefunds);

        var tips = Tips(payments, refunds, input);
        var cancelled = input.Orders.Where(o => o.Status == SnapshotStatus.Cancelled).ToList();
        var drawers = input.Drawers.OrderBy(d => d.Session.OpenedAt).Select(d => Drawer(d.Session, d.Movements)).ToList();
        return new ZReport(
            input.StoreId,
            input.StoreName,
            input.BusinessDate,
            version,
            input.From,
            input.To,
            input.TimeZone,
            input.Currency,
            generatedAt,
            sales,
            paymentSection,
            tips,
            refundSection,
            new ZCancellations(cancelled.Count(o => !paid.ContainsKey(o.OrderId)), cancelled.Count(o => paid.ContainsKey(o.OrderId))),
            new ZDrawers(drawers, drawers.Sum(d => d.Expected), drawers.Sum(d => d.Counted ?? 0), drawers.Sum(d => d.Variance ?? 0)),
            psp,
            sales.TaxCollected - refundSection.TaxRefunded);
    }

    /// <summary>Card payments of the day against the PSP's settled charges (matched by PSP reference).</summary>
    public static ZPsp Reconcile(IReadOnlyList<Payment> cardPayments, IReadOnlyList<PspCharge> charges, Guid storeId, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(cardPayments);
        ArgumentNullException.ThrowIfNull(charges);
        var atPsp = charges.GroupBy(c => c.PspReference).ToDictionary(g => g.Key, g => g.Sum(c => Cents.ToAmount(c.AmountCents)));
        var ours = cardPayments.Where(p => p.Status == PaymentStatus.Succeeded && p.Method == PaymentMethod.Card).ToList();
        var references = ours.Where(p => p.PspReference is not null).Select(p => p.PspReference!).ToHashSet();
        var unmatched = new List<ZPspMismatch>();
        decimal pspTotal = 0;
        foreach (var payment in ours.OrderBy(p => p.CompletedAt))
        {
            var amount = payment.AmountCollected + payment.TipAmount;
            if (payment.PspReference is not { } reference || !atPsp.TryGetValue(reference, out var charged))
            {
                unmatched.Add(new ZPspMismatch(payment.PspReference ?? "", payment.Id, amount, null, "Not found at the PSP"));
                continue;
            }

            pspTotal += charged;
            if (charged != amount)
            {
                unmatched.Add(new ZPspMismatch(reference, payment.Id, amount, charged, "Different amount"));
            }
        }

        foreach (var charge in charges.Where(c => !references.Contains(c.PspReference) && c.At >= from && c.At < to && (c.StoreId is null || c.StoreId == storeId)))
        {
            var amount = Cents.ToAmount(charge.AmountCents);
            pspTotal += amount;
            unmatched.Add(new ZPspMismatch(charge.PspReference, null, null, amount, "Charged at the PSP, not in our records"));
        }

        var ourTotal = ours.Sum(p => p.AmountCollected + p.TipAmount);
        return new ZPsp(true, null, ourTotal, pspTotal, pspTotal - ourTotal, unmatched);
    }

    // The same split as Ordering's totals: taxable = Σ line total of taxed lines, exempt = the rest.
    private static List<ZCategory> Categories(IEnumerable<OrderSnapshot> orders) =>
    [
        .. orders
            .SelectMany(o => JsonSerializer.Deserialize<List<OrderLine>>(o.Lines, EventSerialization.Options) ?? [])
            .GroupBy(l => l.TaxCategory)
            .OrderBy(g => g.Key)
            .Select(g => new ZCategory(g.Key.ToString(), g.Where(l => l.Taxable).Sum(l => l.LineTotal), g.Where(l => !l.Taxable).Sum(l => l.LineTotal))),
    ];

    private static ZTips Tips(IReadOnlyList<Payment> payments, IReadOnlyList<Refund> refunds, ZReportInput input)
    {
        var rows = new Dictionary<Guid, (decimal Card, decimal Cash, int Orders, string? Name)>();
        void Add(Guid? staffId, string? name, decimal card, decimal cash, int orders)
        {
            var key = staffId ?? Guid.Empty;
            var row = rows.GetValueOrDefault(key);
            rows[key] = (row.Card + card, row.Cash + cash, row.Orders + orders, row.Name ?? name);
        }

        foreach (var p in payments)
        {
            Add(p.StaffId, p.StaffName, p.Method == PaymentMethod.Card ? p.TipAmount : 0, p.Method == PaymentMethod.Cash ? p.TipAmount : 0, 1);
        }

        // A tip given back is taken off the tips of whoever took the payment.
        foreach (var r in refunds.Where(r => r.TipRefunded != 0))
        {
            var original = input.RefundedPayments.GetValueOrDefault(r.PaymentId);
            Add(original?.StaffId, original?.StaffName, r.Method == PaymentMethod.Card ? -r.TipRefunded : 0, r.Method == PaymentMethod.Cash ? -r.TipRefunded : 0, 0);
        }

        var byStaff = rows
            .Select(kv => new ZStaffTips(
                kv.Key == Guid.Empty ? null : kv.Key,
                kv.Key == Guid.Empty ? NoStaff : input.StaffNames.GetValueOrDefault(kv.Key) ?? kv.Value.Name ?? kv.Key.ToString(),
                kv.Value.Card,
                kv.Value.Cash,
                kv.Value.Orders))
            .OrderBy(s => s.StaffName, StringComparer.Ordinal)
            .ToList();
        var card = byStaff.Sum(s => s.CardTips);
        var cash = byStaff.Sum(s => s.CashTips);
        return new ZTips(card, cash, card + cash, byStaff);
    }

    private static ZDrawer Drawer(DrawerSession s, IReadOnlyList<CashMovement> movements)
    {
        decimal Sum(CashMovementType type) => movements.Where(m => m.Type == type).Sum(m => m.Amount);
        var expected = s.OpeningFloat + movements.Sum(m => m.Amount);
        return new ZDrawer(
            s.Id, s.DeviceId, s.OpenedAt, s.ClosedAt, s.OpeningFloat, Sum(CashMovementType.Sale), -Sum(CashMovementType.Refund),
            Sum(CashMovementType.PaidIn), -Sum(CashMovementType.PaidOut), -Sum(CashMovementType.TipOut), expected, s.CountedAmount,
            s.CountedAmount is { } counted ? counted - expected : null);
    }

    private static List<ZMethod> Methods<T>(IEnumerable<T> items, Func<T, PaymentMethod> method, Func<T, decimal> amount, Func<T, decimal> tip) =>
        [.. items.GroupBy(method).OrderBy(g => g.Key).Select(g => new ZMethod(
            g.Key.ToString(), g.Count(), g.Sum(amount), g.Sum(tip), g.Sum(i => amount(i) + tip(i))))];
}

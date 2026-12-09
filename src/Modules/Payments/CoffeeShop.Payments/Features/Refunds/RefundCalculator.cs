using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;

namespace CoffeeShop.Payments.Features.Refunds;

/// <summary>What one refund gives back. <c>Amount</c> includes <c>TaxRefunded</c>; the tip is on top.</summary>
internal sealed record RefundAmounts(decimal Amount, decimal TaxRefunded, decimal TipRefunded, IReadOnlyList<RefundLine> Lines)
{
    public decimal Total => Amount + TipRefunded;
}

/// <summary>A refund already made (or on its way) for the same payment.</summary>
internal sealed record PriorRefund(decimal Amount, decimal TaxRefunded, decimal TipRefunded, IReadOnlyList<RefundLine> Lines);

/// <summary>What was paid: the order money collected (cash: rounded), the cash rounding adjustment and the tip.</summary>
internal sealed record PaidAmounts(decimal Collected, decimal RoundingAdjustment, decimal Tip);

/// <summary>Either amounts, or why not: 400 (a bad request) or 409 (more than is left).</summary>
internal sealed record RefundCalculation(RefundAmounts? Amounts, int ErrorStatus = 0, string? Error = null)
{
    public static RefundCalculation Invalid(string error) => new(null, 400, error);

    public static RefundCalculation Conflict(string error) => new(null, 409, error);
}

/// <summary>
/// Refund amounts and tax (T25, plan §10.1). Pure. A full refund gives back what is left of the money collected and of
/// the order's tax. A line refund gives back <c>lineTotal × qty / lineQty</c> to the cent (counted cumulatively, so
/// refunding every unit in pieces adds up to the line total) plus the tax on the refunded <b>taxable</b> lines, rounded
/// half up like the order's tax. Refunds never add up to more than the money collected plus the tip; a line refund
/// over the cash-rounded amount by at most the rounding adjustment is trimmed to what is left.
/// </summary>
internal static class RefundCalculator
{
    public static RefundCalculation Calculate(
        IReadOnlyList<OrderLine> orderLines, decimal taxRate, decimal taxTotal, PaidAmounts paid,
        IReadOnlyList<PriorRefund> prior, IReadOnlyList<RefundLine>? requested, bool refundTip)
    {
        ArgumentNullException.ThrowIfNull(orderLines);
        ArgumentNullException.ThrowIfNull(paid);
        ArgumentNullException.ThrowIfNull(prior);
        var refundedUnits = prior.SelectMany(p => p.Lines).GroupBy(l => l.LineId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        var amountLeft = paid.Collected - prior.Sum(p => p.Amount);
        var taxLeft = Math.Max(0m, taxTotal - prior.Sum(p => p.TaxRefunded));
        var tip = refundTip ? Math.Max(0m, paid.Tip - prior.Sum(p => p.TipRefunded)) : 0m;
        int Left(OrderLine line) => line.Quantity - refundedUnits.GetValueOrDefault(line.LineId);

        if (requested is null)
        {
            var remaining = orderLines.Where(l => Left(l) > 0).Select(l => new RefundLine(l.LineId, Left(l))).ToList();
            var amount = Math.Max(0m, amountLeft);
            return amount == 0m && tip == 0m
                ? RefundCalculation.Conflict("Nothing is left to refund on this order.")
                : new RefundCalculation(new RefundAmounts(amount, Math.Min(taxLeft, amount), tip, remaining));
        }

        if (requested.Count == 0)
        {
            return RefundCalculation.Invalid("Pick at least one line, or leave lines out for a full refund.");
        }

        var byId = orderLines.ToDictionary(l => l.LineId);
        decimal lines = 0m, taxable = 0m;
        foreach (var group in requested.GroupBy(r => r.LineId))
        {
            if (!byId.TryGetValue(group.Key, out var line))
            {
                return RefundCalculation.Invalid($"Line {group.Key} is not on this order.");
            }

            var quantity = group.Sum(r => r.Quantity);
            if (group.Any(r => r.Quantity <= 0))
            {
                return RefundCalculation.Invalid("Quantities must be 1 or more.");
            }

            var before = refundedUnits.GetValueOrDefault(line.LineId);
            if (before + quantity > line.Quantity)
            {
                return RefundCalculation.Conflict($"{line.Name}: {Left(line)} of {line.Quantity} left to refund.");
            }

            var share = Share(line, before + quantity) - Share(line, before);
            lines += share;
            if (line.Taxable)
            {
                taxable += share;
            }
        }

        var tax = Math.Min(Tax(taxable, taxRate), taxLeft);
        var total = lines + tax;
        if (total > amountLeft)
        {
            if (total - amountLeft > paid.RoundingAdjustment || amountLeft < 0m)
            {
                return RefundCalculation.Conflict($"Refunds cannot add up to more than was paid; {Math.Max(0m, amountLeft):0.00} is left.");
            }

            total = amountLeft; // cash was rounded down when paid: give back what was taken
            tax = Math.Min(tax, total);
        }

        var refunded = requested.GroupBy(r => r.LineId).Select(g => new RefundLine(g.Key, g.Sum(r => r.Quantity))).ToList();
        return total == 0m && tip == 0m
            ? RefundCalculation.Conflict("These lines have no amount to refund.")
            : new RefundCalculation(new RefundAmounts(total, tax, tip, refunded));
    }

    /// <summary>Tax as Ordering computes it: half up to the cent.</summary>
    public static decimal Tax(decimal taxable, decimal rate) => decimal.Round(taxable * rate, 2, MidpointRounding.AwayFromZero);

    private static decimal Share(OrderLine line, int units) =>
        units == line.Quantity ? line.LineTotal : decimal.Round(line.LineTotal * units / line.Quantity, 2, MidpointRounding.AwayFromZero);
}

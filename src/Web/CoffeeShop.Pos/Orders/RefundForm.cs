using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Web.Shared;

namespace CoffeeShop.Pos.Orders;

/// <summary>
/// The refund screen's state (T25): the whole order or some units per line, the tip, a reason and how the money goes
/// back. The estimate follows Payments' rules (line share to the cent, tax only on taxable lines, never more than is
/// left); the server's answer is the final amount. One refund id per form, so a retry after a lost answer is the same refund.
/// </summary>
public sealed class RefundForm(OrderResponse order, PaymentInfo payment, IReadOnlyList<RefundInfo> refunds)
{
    private readonly Dictionary<Guid, int> _picked = [];
    private readonly IReadOnlyList<RefundInfo> _counted = [.. refunds.Where(r => r.Status != RefundStatus.Failed)];

    public OrderResponse Order => order;

    public PaymentInfo Payment => payment;

    public Guid RefundId { get; private set; } = Guid.CreateVersion7();

    public bool WholeOrder { get; set; } = true;

    public bool RefundTip { get; set; }

    public string Reason { get; set; } = "";

    public PaymentMethod Method { get; set; } = payment.Method;

    /// <summary>Order money (with tax) not yet refunded.</summary>
    public decimal AmountLeft => Math.Max(0m, payment.AmountCollected - _counted.Sum(r => r.Amount));

    public decimal TipLeft => Math.Max(0m, payment.TipAmount - _counted.Sum(r => r.TipRefunded));

    public int Refunded(Guid lineId) => _counted.SelectMany(r => r.Lines ?? []).Where(l => l.LineId == lineId).Sum(l => l.Quantity);

    public int Left(OrderLineResponse line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return AmountLeft == 0m ? 0 : line.Quantity - Refunded(line.LineId);
    }

    public int Picked(Guid lineId) => _picked.GetValueOrDefault(lineId);

    public void Pick(OrderLineResponse line, int delta)
    {
        ArgumentNullException.ThrowIfNull(line);
        var quantity = Math.Clamp(Picked(line.LineId) + delta, 0, Left(line));
        if (quantity == 0)
        {
            _picked.Remove(line.LineId);
        }
        else
        {
            _picked[line.LineId] = quantity;
        }
    }

    /// <summary>What the customer gets back, tip included (an estimate for a line refund).</summary>
    public decimal Estimate
    {
        get
        {
            var amount = WholeOrder ? AmountLeft : Math.Min(AmountLeft, LinesAmount());
            return amount + (RefundTip ? TipLeft : 0m);
        }
    }

    public bool CanSubmit => !string.IsNullOrWhiteSpace(Reason) && Estimate > 0m && (WholeOrder || _picked.Count > 0);

    public CreateRefundRequest ToRequest() => new(
        RefundId, order.Id, WholeOrder ? null : [.. _picked.Select(p => new RefundLine(p.Key, p.Value))], RefundTip, Reason.Trim(),
        Method == payment.Method ? null : Method);

    private decimal LinesAmount()
    {
        decimal lines = 0m, taxable = 0m;
        foreach (var line in order.Lines.Where(l => _picked.ContainsKey(l.LineId)))
        {
            var before = Refunded(line.LineId);
            var share = Share(line, before + Picked(line.LineId)) - Share(line, before);
            lines += share;
            taxable += line.Taxable ? share : 0m;
        }

        var taxableTotal = order.Lines.Where(l => l.Taxable).Sum(l => l.LineTotal);
        var tax = taxableTotal == 0m ? 0m : decimal.Round(order.TaxTotal * taxable / taxableTotal, 2, MidpointRounding.AwayFromZero);
        return lines + tax;
    }

    private static decimal Share(OrderLineResponse line, int units) =>
        units == line.Quantity ? line.LineTotal : decimal.Round(line.LineTotal * units / line.Quantity, 2, MidpointRounding.AwayFromZero);
}

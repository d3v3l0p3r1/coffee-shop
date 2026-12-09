using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.Refunds;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Refund amounts and tax (T25 acceptance 2, 3) on the T18 worked example: a latte 6.00 (taxable) and bagels 14.00
/// (exempt, 2 units) at 8.875 %: tax 0.53, total 20.53.
/// </summary>
public sealed class RefundCalculatorTests
{
    private const decimal Rate = 0.08875m;
    private static readonly OrderLine Latte = Line("Latte", 1, 6.00m, taxable: true);
    private static readonly OrderLine Bagels = Line("Bagel", 2, 14.00m, taxable: false);
    private static readonly OrderLine[] Order = [Latte, Bagels];
    private static readonly PaidAmounts Card = new(20.53m, 0m, 2.00m);

    [Fact]
    public void Refunding_every_line_gives_back_the_order_tax_and_total()
    {
        var amounts = Calculate(Card, [], [new(Latte.LineId, 1), new(Bagels.LineId, 2)]).Amounts!;

        Assert.Equal((20.53m, 0.53m, 0m), (amounts.Amount, amounts.TaxRefunded, amounts.TipRefunded));
    }

    [Fact]
    public void Tax_is_refunded_only_on_taxable_lines()
    {
        var bagels = Calculate(Card, [], [new(Bagels.LineId, 2)]).Amounts!;
        var latte = Calculate(Card, [], [new(Latte.LineId, 1)]).Amounts!;

        Assert.Equal((14.00m, 0m), (bagels.Amount, bagels.TaxRefunded));
        Assert.Equal((6.53m, 0.53m), (latte.Amount, latte.TaxRefunded));
    }

    [Fact]
    public void Units_refunded_one_by_one_add_up_to_the_line_total()
    {
        var odd = Line("Muffin", 3, 10.00m, taxable: false);
        var paid = new PaidAmounts(10.00m, 0m, 0m);
        var first = Calculate(paid, [], [new(odd.LineId, 1)], [odd]).Amounts!;
        var second = Calculate(paid, [Prior(first)], [new(odd.LineId, 1)], [odd]).Amounts!;
        var third = Calculate(paid, [Prior(first), Prior(second)], [new(odd.LineId, 1)], [odd]).Amounts!;

        Assert.Equal([3.33m, 3.34m, 3.33m], [first.Amount, second.Amount, third.Amount]);
        Assert.Equal(10.00m, first.Amount + second.Amount + third.Amount);
        var fourth = Calculate(paid, [Prior(first), Prior(second), Prior(third)], [new(odd.LineId, 1)], [odd]);
        Assert.Equal(409, fourth.ErrorStatus);
    }

    [Fact]
    public void A_full_refund_gives_back_what_is_left_and_the_tip_only_when_asked()
    {
        var latte = Calculate(Card, [], [new(Latte.LineId, 1)]).Amounts!;

        var rest = Calculate(Card, [Prior(latte)], null).Amounts!;
        var withTip = Calculate(Card, [Prior(latte)], null, refundTip: true).Amounts!;

        Assert.Equal((14.00m, 0m, 0m), (rest.Amount, rest.TaxRefunded, rest.TipRefunded));
        Assert.Equal([new RefundLine(Bagels.LineId, 2)], rest.Lines);
        Assert.Equal((14.00m, 2.00m, 16.00m), (withTip.Amount, withTip.TipRefunded, withTip.Total));
    }

    [Fact]
    public void Refunds_never_add_up_to_more_than_was_paid()
    {
        var full = Calculate(Card, [], null, refundTip: true).Amounts!;

        var again = Calculate(Card, [Prior(full)], null, refundTip: true);
        var aLine = Calculate(Card, [Prior(full)], [new(Bagels.LineId, 1)]);

        Assert.Equal((409, 409), (again.ErrorStatus, aLine.ErrorStatus));
    }

    [Fact]
    public void Cash_rounded_down_at_payment_is_trimmed_from_the_last_refund()
    {
        var cash = new PaidAmounts(20.50m, 0.03m, 0m);
        var latte = Calculate(cash, [], [new(Latte.LineId, 1)]).Amounts!;

        var bagels = Calculate(cash, [Prior(latte)], [new(Bagels.LineId, 2)]).Amounts!;

        Assert.Equal((6.53m, 13.97m), (latte.Amount, bagels.Amount));
        Assert.Equal(20.50m, latte.Amount + bagels.Amount);
    }

    [Fact]
    public void Unknown_lines_and_zero_quantities_are_bad_requests()
    {
        Assert.Equal(400, Calculate(Card, [], [new(Guid.CreateVersion7(), 1)]).ErrorStatus);
        Assert.Equal(400, Calculate(Card, [], [new(Latte.LineId, 0)]).ErrorStatus);
        Assert.Equal(400, Calculate(Card, [], []).ErrorStatus);
        Assert.Equal(409, Calculate(Card, [], [new(Bagels.LineId, 3)]).ErrorStatus);
    }

    private static RefundCalculation Calculate(
        PaidAmounts paid, PriorRefund[] prior, RefundLine[]? lines, OrderLine[]? order = null, bool refundTip = false) =>
        RefundCalculator.Calculate(order ?? Order, Rate, order is null ? 0.53m : 0m, paid, prior, lines, refundTip);

    private static PriorRefund Prior(RefundAmounts a) => new(a.Amount, a.TaxRefunded, a.TipRefunded, a.Lines);

    private static OrderLine Line(string name, int quantity, decimal total, bool taxable) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), name, "M", quantity, total / quantity, [], total,
        taxable ? TaxCategory.PreparedFoodAndDrink : TaxCategory.PackagedGroceryFood, taxable, null, Station.Bar, null);
}

using System.Text.Json;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Features.Refunds;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// The receipt document (T26 acceptance 1) on the T18 worked examples: to go, paid in cash (rounding, tendered, change,
/// a cash tip); dine in, paid by card with a tip; a refund receipt. The cash one is compared as JSON.
/// </summary>
public sealed class ReceiptBuilderTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 9, 19, 5, 0, TimeSpan.Zero); // 14:05 in New York
    private static readonly ReceiptStoreInfo Shop = new("Manhattan", "MAN1", "12 Main St, New York, NY 10001", "(212) 555-0100", null, "Thank you!", "America/New_York");
    private static readonly Guid LatteId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly Guid BagelsId = Guid.Parse("0193a000-0000-7000-8000-000000000002");

    [Fact]
    public void To_go_in_cash_shows_tax_on_the_latte_only_the_rounding_and_the_change()
    {
        var order = Order(ConsumptionMode.ToGo, bagelsTaxable: false, tax: 0.53m);
        var payment = new Payment
        {
            Method = PaymentMethod.Cash,
            AmountDue = 20.53m,
            AmountCollected = 20.50m,
            RoundingAdjustment = 0.03m,
            TipAmount = 0.50m,
            CashTendered = 25.00m,
            ChangeGiven = 4.00m,
            StaffName = "Ana",
        };

        var document = ReceiptBuilder.Sale("MAN1-2026-000123", Shop, order, Lines(bagelsTaxable: false), payment, "NY sales tax", At);

        Assert.Equal("""
            {"kind":"Sale","receiptNumber":"MAN1-2026-000123","originalReceiptNumber":null,"store":{"name":"Manhattan","address":"12 Main St, New York, NY 10001","phone":"(212) 555-0100","certificateOfAuthority":null},"issuedAt":"2026-12-09T19:05:00+00:00","localTime":"2026-12-09 14:05","orderNumber":57,"cashier":"Ana","mode":"TO GO","lines":[{"quantity":1,"name":"Latte","size":"M","modifiers":[{"name":"Oat milk","quantity":1,"price":0.75}],"amount":6.00,"taxable":true},{"quantity":1,"name":"Bagels (dozen)","size":"R","modifiers":[],"amount":14.00,"taxable":false}],"subtotal":20.00,"discounts":0,"taxableSales":6.00,"taxLabel":"NY sales tax 8.875%","tax":0.53,"total":20.53,"payment":{"method":"Cash","cardBrand":null,"cardLast4":null,"pspReference":null,"cashRounding":-0.03,"amountPaid":21.00,"tendered":25.00,"change":4.00},"tip":0.50,"refund":null,"footer":"Thank you!","currency":"USD"}
            """, JsonSerializer.Serialize(document, EventSerialization.Options));
    }

    [Fact]
    public void Dine_in_by_card_taxes_both_items_and_shows_the_tip_separately()
    {
        var order = Order(ConsumptionMode.DineIn, bagelsTaxable: true, tax: 1.78m);
        var payment = new Payment
        {
            Method = PaymentMethod.Card,
            AmountDue = 21.78m,
            AmountCollected = 21.78m,
            TipAmount = 3.92m,
            CardBrand = "visa",
            CardLast4 = "4242",
            PspReference = "pi_123",
        };

        var d = ReceiptBuilder.Sale("MAN1-2026-000124", Shop, order, Lines(bagelsTaxable: true), payment, "NY sales tax", At);

        Assert.Equal(("FOR HERE", 20.00m, 1.78m, 21.78m), (d.Mode, d.TaxableSales, d.Tax, d.Total));
        Assert.All(d.Lines, l => Assert.True(l.Taxable));
        Assert.Equal(("Card", "visa", "4242", "pi_123", 0m, 25.70m, (decimal?)null), (d.Payment.Method, d.Payment.CardBrand, d.Payment.CardLast4, d.Payment.PspReference, d.Payment.CashRounding, d.Payment.AmountPaid, d.Payment.Tendered));
        Assert.Equal(3.92m, d.Tip);
        Assert.Null(d.Cashier);
        var pdf = ReceiptPdf.Render(d);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
    }

    [Fact]
    public void A_refund_receipt_lists_the_refunded_items_and_points_to_the_sale()
    {
        var order = Order(ConsumptionMode.ToGo, bagelsTaxable: false, tax: 0.53m);
        var payment = new Payment { Method = PaymentMethod.Card, AmountCollected = 20.53m, CardBrand = "visa", CardLast4 = "4242", PspReference = "pi_9" };
        var refund = new Refund
        {
            Method = PaymentMethod.Card,
            Amount = 6.53m,
            TaxRefunded = 0.53m,
            Reason = "Cold",
            PspRefundId = "re_1",
            StaffName = "Mia",
        };

        var d = ReceiptBuilder.ForRefund(
            "MAN1-2026-000130", "MAN1-2026-000124", Shop, order, Lines(bagelsTaxable: false), payment, refund, [new RefundLine(LatteId, 1)], "NY sales tax", At);

        Assert.Equal(("Refund", "MAN1-2026-000124", "Mia"), (d.Kind, d.OriginalReceiptNumber, d.Cashier));
        var line = Assert.Single(d.Lines);
        Assert.Equal(("Latte", 6.00m, true), (line.Name, line.Amount, line.Taxable));
        Assert.Equal((6.00m, 6.00m, 0.53m, 6.53m), (d.Subtotal, d.TaxableSales, d.Tax, d.Total));
        Assert.Equal(("re_1", 6.53m, "4242"), (d.Payment.PspReference, d.Payment.AmountPaid, d.Payment.CardLast4));
        Assert.Equal("Cold", d.Refund!.Reason);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(ReceiptPdf.Render(d), 0, 4));
    }

    [Theory]
    [InlineData(0.08875, "NY sales tax 8.875%")]
    [InlineData(0.08, "NY sales tax 8%")]
    public void The_tax_line_names_the_rate(decimal rate, string expected) =>
        Assert.Equal(expected, ReceiptBuilder.TaxLabel("NY sales tax", rate));

    private static OrderSnapshot Order(ConsumptionMode mode, bool bagelsTaxable, decimal tax) => new()
    {
        OrderId = Guid.CreateVersion7(),
        OrderNumber = 57,
        ConsumptionMode = mode,
        Subtotal = 20.00m,
        TaxableSubtotal = bagelsTaxable ? 20.00m : 6.00m,
        ExemptSubtotal = bagelsTaxable ? 0m : 14.00m,
        TaxRate = 0.08875m,
        TaxTotal = tax,
        Total = 20.00m + tax,
        Currency = "USD",
    };

    private static OrderLine[] Lines(bool bagelsTaxable) =>
    [
        new(LatteId, Guid.CreateVersion7(), "Latte", "M", 1, 5.25m, [new OrderLineModifier(Guid.CreateVersion7(), "Oat milk", 0.75m, 1)], 6.00m,
            TaxCategory.PreparedFoodAndDrink, true, null, Station.Bar, null),
        new(BagelsId, Guid.CreateVersion7(), "Bagels (dozen)", "R", 1, 14.00m, [], 14.00m, TaxCategory.PackagedGroceryFood, bagelsTaxable, null, Station.Food, null),
    ];
}

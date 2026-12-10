using System.Globalization;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Orders;
using CoffeeShop.Payments.Features.Refunds;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>The store's receipt settings, from its replica of <c>StoreSettingsChanged</c>.</summary>
internal sealed record ReceiptStoreInfo(
    string Name, string? Code, string? Address, string? Phone, string? CertificateOfAuthority, string? Footer, string TimeZone);

/// <summary>
/// Builds the receipt document (T26, plan §10.1). Pure. Tax is shown with the taxable sales and the rate; taxable lines
/// carry the <b>T</b> marker; the tip is separate; cash shows the rounding, the amount paid, tendered and change. There
/// is never a surcharge or processing fee line.
/// </summary>
internal static class ReceiptBuilder
{
    public static ReceiptDocument Sale(
        string number, ReceiptStoreInfo store, OrderSnapshot order, IReadOnlyList<OrderLine> lines, Payment payment, string taxLabel, DateTimeOffset issuedAt)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(payment);
        var cash = payment.Method == PaymentMethod.Cash;
        return new ReceiptDocument(
            nameof(ReceiptKind.Sale), number, null, Store(store), issuedAt, LocalTime(issuedAt, store.TimeZone), order.OrderNumber, payment.StaffName,
            Mode(order.ConsumptionMode),
            [.. lines.Select(l => new ReceiptLine(l.Quantity, l.Name, l.SizeCode, Modifiers(l), l.LineTotal, l.Taxable))],
            order.Subtotal, order.DiscountTotal, order.TaxableSubtotal, TaxLabel(taxLabel, order.TaxRate), order.TaxTotal, order.Total,
            new ReceiptPayment(
                payment.Method.ToString(), payment.CardBrand, payment.CardLast4, cash ? null : payment.PspReference,
                cash ? -payment.RoundingAdjustment : 0m, payment.AmountCollected + payment.TipAmount, payment.CashTendered, payment.ChangeGiven),
            payment.TipAmount, null, store.Footer, order.Currency);
    }

    public static ReceiptDocument ForRefund(
        string number, string? originalNumber, ReceiptStoreInfo store, OrderSnapshot order, IReadOnlyList<OrderLine> lines, Payment payment,
        Refund refund, IReadOnlyList<RefundLine> refunded, string taxLabel, DateTimeOffset issuedAt)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(payment);
        ArgumentNullException.ThrowIfNull(refund);
        ArgumentNullException.ThrowIfNull(refunded);
        var byId = lines.ToDictionary(l => l.LineId);
        var items = refunded.Where(r => byId.ContainsKey(r.LineId)).Select(r =>
        {
            var line = byId[r.LineId];
            var amount = r.Quantity == line.Quantity ? line.LineTotal : decimal.Round(line.LineTotal * r.Quantity / line.Quantity, 2, MidpointRounding.AwayFromZero);
            return new ReceiptLine(r.Quantity, line.Name, line.SizeCode, Modifiers(line), amount, line.Taxable);
        }).ToList();
        var subtotal = refund.Amount - refund.TaxRefunded;
        var card = refund.Method == PaymentMethod.Card;
        return new ReceiptDocument(
            nameof(ReceiptKind.Refund), number, originalNumber, Store(store), issuedAt, LocalTime(issuedAt, store.TimeZone), order.OrderNumber, refund.StaffName,
            Mode(order.ConsumptionMode), items, subtotal, 0m, Math.Min(subtotal, items.Where(i => i.Taxable).Sum(i => i.Amount)),
            TaxLabel(taxLabel, order.TaxRate), refund.TaxRefunded, refund.Total,
            new ReceiptPayment(
                refund.Method.ToString(), card ? payment.CardBrand : null, card ? payment.CardLast4 : null, refund.PspRefundId, 0m, refund.Total, null, null),
            refund.TipRefunded, new ReceiptRefund(refund.Amount, refund.TaxRefunded, refund.TipRefunded, refund.Total, refund.Reason), store.Footer, order.Currency);
    }

    /// <summary><c>NY sales tax 8.875%</c>.</summary>
    public static string TaxLabel(string label, decimal rate) =>
        string.Create(CultureInfo.InvariantCulture, $"{label} {rate * 100m:0.###}%");

    public static string LocalTime(DateTimeOffset at, string timeZone)
    {
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out var found) ? found : TimeZoneInfo.Utc;
        return TimeZoneInfo.ConvertTime(at, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static ReceiptStore Store(ReceiptStoreInfo s) => new(s.Name, s.Address, s.Phone, s.CertificateOfAuthority);

    private static string Mode(ConsumptionMode mode) => mode == ConsumptionMode.DineIn ? "FOR HERE" : "TO GO";

    private static List<ReceiptModifier> Modifiers(OrderLine line) =>
        [.. line.Modifiers.Select(m => new ReceiptModifier(m.Name, m.Quantity, m.PriceDelta * m.Quantity))];
}

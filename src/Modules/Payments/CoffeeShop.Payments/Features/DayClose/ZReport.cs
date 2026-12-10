namespace CoffeeShop.Payments.Features.DayClose;

/// <summary>
/// The Z report of one business day (T27). Money in the store currency. Sales come from the orders of the day that were
/// paid (a paid order cancelled later is still a sale; its refund is in <see cref="Refunds"/>); refunds and drawers
/// count by the time they happened, within the business day's window.
/// </summary>
internal sealed record ZReport(
    Guid StoreId,
    string? StoreName,
    DateOnly BusinessDate,
    int Version,
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    string Currency,
    DateTimeOffset GeneratedAt,
    ZSales Sales,
    ZPayments Payments,
    ZTips Tips,
    ZRefunds Refunds,
    ZCancellations Cancellations,
    ZDrawers Drawers,
    ZPsp Psp,
    decimal NetTaxDue);

/// <summary>
/// Gross = Σ line gross before discounts; net = taxable + exempt; total = net + tax. <c>ByCategory</c> (T28): net sales
/// per tax category, taxable and exempt; null in reports closed before T28.
/// </summary>
internal sealed record ZSales(
    int OrdersCount, decimal GrossSales, decimal Discounts, decimal NetSales, decimal TaxableSales, decimal ExemptSales, decimal TaxCollected, decimal TotalWithTax,
    IReadOnlyList<ZCategory>? ByCategory = null);

/// <summary>Net sales (after discounts) of one tax category, split by whether the line was taxed (it depends on for here / to go).</summary>
internal sealed record ZCategory(string TaxCategory, decimal Taxable, decimal Exempt);

/// <summary>Per method: payments (or refunds), the order money, the tips and both together.</summary>
internal sealed record ZMethod(string Method, int Count, decimal Amount, decimal Tips, decimal Total);

/// <summary><c>CardTotal</c> includes tips (what the PSP charged); <c>CashCollected</c> is the rounded cash for orders, without tips.</summary>
internal sealed record ZPayments(IReadOnlyList<ZMethod> ByMethod, decimal CardTotal, decimal CashCollected, decimal CashRounding);

/// <summary>Tips taken by a staff member on the day's payments, less tips refunded on the day; <c>OrdersCount</c> = paid orders they took.</summary>
internal sealed record ZStaffTips(Guid? StaffId, string StaffName, decimal CardTips, decimal CashTips, int OrdersCount)
{
    public decimal Total => CardTips + CashTips;
}

internal sealed record ZTips(decimal CardTips, decimal CashTips, decimal Total, IReadOnlyList<ZStaffTips> ByStaff);

/// <summary>Succeeded refunds of the day: <c>Amount</c> includes the tax refunded, the tips refunded are on top.</summary>
internal sealed record ZRefunds(int Count, decimal Amount, decimal TaxRefunded, decimal TipsRefunded, decimal Total, IReadOnlyList<ZMethod> ByMethod, int PendingCount);

internal sealed record ZCancellations(int Unpaid, int Paid);

internal sealed record ZDrawer(
    Guid Id, Guid DeviceId, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt, decimal OpeningFloat, decimal CashSales, decimal CashRefunds,
    decimal PaidIn, decimal PaidOut, decimal TipOut, decimal Expected, decimal? Counted, decimal? Variance);

internal sealed record ZDrawers(IReadOnlyList<ZDrawer> Sessions, decimal Expected, decimal Counted, decimal Variance);

/// <summary>
/// Card totals against the PSP for the same window. <c>Checked</c> false when the PSP could not be read (<c>Error</c>).
/// <c>Unmatched</c>: our payment missing at the PSP, a different amount, or a PSP charge we do not have.
/// </summary>
internal sealed record ZPsp(bool Checked, string? Error, decimal OurCardTotal, decimal PspCardTotal, decimal Difference, IReadOnlyList<ZPspMismatch> Unmatched)
{
    public static ZPsp NotChecked(string reason) => new(false, reason, 0, 0, 0, []);
}

internal sealed record ZPspMismatch(string PspReference, Guid? PaymentId, decimal? Ours, decimal? Psp, string Problem);

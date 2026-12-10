using CoffeeShop.Payments.Features.Receipts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CoffeeShop.Payments.Features.DayClose;

/// <summary>The Z report as an A4 PDF for the accountant (QuestPDF, the licence is set by <see cref="ReceiptPdf"/>).</summary>
internal static class ZReportPdf
{
    static ZReportPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Render(ZReport z, bool superseded)
    {
        ArgumentNullException.ThrowIfNull(z);
        static string M(decimal value) => ReceiptPdf.Money(value);
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(15, Unit.Millimetre);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(col =>
            {
                col.Item().Text($"Z report {z.BusinessDate:yyyy-MM-dd}{(superseded ? " (superseded)" : "")}").Bold().FontSize(14);
                col.Item().Text($"{z.StoreName} · version {z.Version} · {z.TimeZone} · generated {z.GeneratedAt:yyyy-MM-dd HH:mm} UTC").FontColor(Colors.Grey.Darken1);
            });
            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(6);
                Section(col, "Sales", [
                    ("Orders", z.Sales.OrdersCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Gross sales", M(z.Sales.GrossSales)), ("Discounts", M(-z.Sales.Discounts)), ("Net sales", M(z.Sales.NetSales)),
                    ("Taxable sales", M(z.Sales.TaxableSales)), ("Exempt sales", M(z.Sales.ExemptSales)), ("Tax collected", M(z.Sales.TaxCollected)),
                    ("Total with tax", M(z.Sales.TotalWithTax))]);
                Section(col, "Payments", [
                    .. z.Payments.ByMethod.Select(m => ($"{m.Method} ({m.Count})", $"{M(m.Amount)} + tips {M(m.Tips)} = {M(m.Total)}")),
                    ("Card total (with tips)", M(z.Payments.CardTotal)), ("Cash collected", M(z.Payments.CashCollected)), ("Cash rounding", M(z.Payments.CashRounding))]);
                Section(col, "Tips", [
                    .. z.Tips.ByStaff.Select(s => ($"{s.StaffName} ({s.OrdersCount} orders)", $"card {M(s.CardTips)} · cash {M(s.CashTips)}")),
                    ("Card tips", M(z.Tips.CardTips)), ("Cash tips", M(z.Tips.CashTips)), ("All tips", M(z.Tips.Total))]);
                Section(col, "Refunds", [
                    .. z.Refunds.ByMethod.Select(m => ($"{m.Method} ({m.Count})", $"{M(m.Amount)} + tips {M(m.Tips)} = {M(m.Total)}")),
                    ("Refunded (with tax)", M(z.Refunds.Amount)), ("Tax refunded", M(z.Refunds.TaxRefunded)), ("Tips refunded", M(z.Refunds.TipsRefunded)),
                    ("Pending refunds", z.Refunds.PendingCount.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
                Section(col, "Cancellations", [
                    ("Unpaid orders cancelled", z.Cancellations.Unpaid.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    ("Paid orders cancelled (refunded)", z.Cancellations.Paid.ToString(System.Globalization.CultureInfo.InvariantCulture))]);
                Section(col, "Cash drawers", [
                    .. z.Drawers.Sessions.Select(d => ($"Opened {d.OpenedAt:HH:mm} UTC",
                        $"float {M(d.OpeningFloat)} · sales {M(d.CashSales)} · refunds {M(-d.CashRefunds)} · in {M(d.PaidIn)} · out {M(-d.PaidOut)} · expected {M(d.Expected)} · counted {(d.Counted is { } c ? M(c) : "–")} · variance {(d.Variance is { } v ? M(v) : "–")}")),
                    ("Expected", M(z.Drawers.Expected)), ("Counted", M(z.Drawers.Counted)), ("Variance", M(z.Drawers.Variance))]);
                Section(col, "Card reconciliation with the PSP", z.Psp.Checked
                    ? [("Our card total", M(z.Psp.OurCardTotal)), ("PSP card total", M(z.Psp.PspCardTotal)), ("Difference", M(z.Psp.Difference)),
                        .. z.Psp.Unmatched.Select(u => (u.PspReference, $"{u.Problem}: ours {(u.Ours is { } o ? M(o) : "–")}, PSP {(u.Psp is { } p ? M(p) : "–")}"))]
                    : [("Not checked", z.Psp.Error ?? "")]);
                Section(col, "Net tax due for the day", [("Tax collected − tax refunded", M(z.NetTaxDue))]);
            });
            page.Footer().AlignRight().Text(t =>
            {
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Section(ColumnDescriptor col, string title, IEnumerable<(string Label, string Value)> rows)
    {
        col.Item().PaddingTop(4).Text(title).Bold().FontSize(11);
        foreach (var (label, value) in rows)
        {
            col.Item().Row(row =>
            {
                row.RelativeItem(2).Text(label);
                row.RelativeItem(3).AlignRight().Text(value);
            });
        }
    }
}

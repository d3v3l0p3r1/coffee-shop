using System.Globalization;
using CoffeeShop.Payments.Features.Receipts;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CoffeeShop.Payments.Features.SalesTax;

/// <summary>The sales tax report as an A4 PDF: the same figures as the CSV (QuestPDF, Community licence).</summary>
internal static class SalesTaxPdf
{
    private static readonly string[] Heads = ["Date", "Z", "Net sales", "Taxable", "Exempt", "Tax", "Tax refunded", "Net tax due"];

    static SalesTaxPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Render(SalesTaxReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        static string M(decimal value) => ReceiptPdf.Money(value);
        static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(15, Unit.Millimetre);
            page.DefaultTextStyle(t => t.FontSize(9));
            page.Header().Column(col =>
            {
                col.Item().Text($"Sales tax report {D(r.From)} to {D(r.To)}").Bold().FontSize(14);
                col.Item().Text($"{r.StoreName} · jurisdiction {r.Jurisdiction ?? "–"} · {r.DaysClosed} of {r.DaysInPeriod} days closed · generated {r.GeneratedAt:yyyy-MM-dd HH:mm} UTC").FontColor(Colors.Grey.Darken1);
            });
            page.Content().PaddingTop(8).Column(col =>
            {
                col.Spacing(3);
                foreach (var warning in r.Warnings)
                {
                    col.Item().Text(warning).FontColor(Colors.Red.Darken2);
                }

                Line(col, "Gross sales", M(r.GrossSales));
                Line(col, "Discounts", M(-r.Discounts));
                Line(col, "Net sales", M(r.NetSales), bold: true);
                Line(col, "Taxable sales", M(r.TaxableSales));
                Line(col, "Exempt sales", M(r.ExemptSales));
                foreach (var category in r.ExemptByCategory)
                {
                    Line(col, $"   {category.TaxCategory}", M(category.Amount));
                }

                Line(col, "Tax collected", M(r.TaxCollected));
                Line(col, "Tax refunded", M(-r.TaxRefunded));
                Line(col, "Refunded sales (without tax)", M(r.RefundedSales));
                Line(col, "Net tax due", M(r.NetTaxDue), bold: true);

                col.Item().PaddingTop(10).Text("Closed days").Bold().FontSize(11);
                col.Item().Table(table =>
                {
                    table.ColumnsDefinition(c =>
                    {
                        c.RelativeColumn(2);
                        c.RelativeColumn(1);
                        for (var i = 0; i < 6; i++)
                        {
                            c.RelativeColumn(2);
                        }
                    });
                    foreach (var head in Heads)
                    {
                        table.Cell().Text(head).Bold();
                    }

                    foreach (var d in r.Days)
                    {
                        table.Cell().Text(D(d.BusinessDate));
                        table.Cell().Text(d.Version.ToString(CultureInfo.InvariantCulture));
                        foreach (var value in new[] { d.NetSales, d.TaxableSales, d.ExemptSales, d.TaxCollected, d.TaxRefunded, d.NetTaxDue })
                        {
                            table.Cell().AlignRight().Text(M(value));
                        }
                    }
                });
            });
            page.Footer().AlignRight().Text(t =>
            {
                t.CurrentPageNumber();
                t.Span(" / ");
                t.TotalPages();
            });
        })).GeneratePdf();
    }

    private static void Line(ColumnDescriptor col, string label, string value, bool bold = false) =>
        col.Item().Row(row =>
        {
            var l = row.RelativeItem().Text(label);
            var v = row.ConstantItem(120).AlignRight().Text(value);
            if (bold)
            {
                l.Bold();
                v.Bold();
            }
        });
}

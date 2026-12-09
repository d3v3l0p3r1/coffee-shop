using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>
/// Renders a receipt document as an 80 mm wide PDF (QuestPDF, Community licence: free under USD 1M annual revenue;
/// set here once). Only values from the document are printed.
/// </summary>
internal static class ReceiptPdf
{
    static ReceiptPdf() => QuestPDF.Settings.License = LicenseType.Community;

    public static byte[] Render(ReceiptDocument d)
    {
        ArgumentNullException.ThrowIfNull(d);
        return Document.Create(container => container.Page(page =>
        {
            page.ContinuousSize(80, Unit.Millimetre);
            page.Margin(4, Unit.Millimetre);
            page.DefaultTextStyle(t => t.FontSize(8));
            page.Content().Column(col =>
            {
                col.Spacing(2);
                col.Item().AlignCenter().Text(d.Store.Name).Bold().FontSize(11);
                Centered(col, d.Store.Address);
                Centered(col, d.Store.Phone);
                Centered(col, d.Store.CertificateOfAuthority is { } cert ? $"Certificate of Authority {cert}" : null);
                col.Item().PaddingTop(4).AlignCenter().Text(d.Kind == nameof(ReceiptKind.Refund) ? "REFUND" : d.Mode).Bold();
                Pair(col, $"Receipt {d.ReceiptNumber}", d.LocalTime);
                Pair(col, $"Order #{d.OrderNumber}", d.Cashier is { } cashier ? $"Cashier: {cashier}" : "");
                if (d.OriginalReceiptNumber is { } original)
                {
                    col.Item().Text($"Original receipt {original}");
                }

                Rule(col);
                foreach (var line in d.Lines)
                {
                    Pair(col, $"{line.Quantity} × {line.Name}{(line.Size is { Length: > 0 } size ? $" ({size})" : "")}", $"{Money(line.Amount)}{(line.Taxable ? " T" : "  ")}");
                    foreach (var modifier in line.Modifiers)
                    {
                        Pair(col, $"   {(modifier.Quantity > 1 ? $"{modifier.Quantity} × " : "")}{modifier.Name}", modifier.Price == 0 ? "" : Money(modifier.Price) + "  ", light: true);
                    }
                }

                Rule(col);
                Pair(col, "Subtotal", Money(d.Subtotal));
                if (d.Discounts != 0)
                {
                    Pair(col, "Discounts", Money(-d.Discounts));
                }

                Pair(col, "Taxable sales", Money(d.TaxableSales));
                Pair(col, d.TaxLabel, Money(d.Tax));
                Pair(col, d.Refund is null ? "Total" : "Total refunded", Money(d.Total), bold: true);
                if (d.Payment.CashRounding != 0)
                {
                    Pair(col, "Cash rounding", Money(d.Payment.CashRounding));
                }

                if (d.Tip != 0)
                {
                    Pair(col, d.Refund is null ? "Tip – thank you" : "Tip refunded", Money(d.Tip));
                }

                Rule(col);
                var method = d.Payment.Method == "Card" ? $"{d.Payment.CardBrand} •••• {d.Payment.CardLast4}" : "Cash";
                Pair(col, d.Refund is null ? $"Paid: {method}" : $"Refunded to: {method}", Money(d.Payment.AmountPaid));
                if (d.Payment.Tendered is { } tendered)
                {
                    Pair(col, "Tendered", Money(tendered));
                    Pair(col, "Change", Money(d.Payment.Change ?? 0));
                }

                if (d.Payment.PspReference is { } reference)
                {
                    col.Item().Text($"Ref {reference}").FontSize(6).FontColor(Colors.Grey.Darken1);
                }

                if (d.Refund is { } refund)
                {
                    col.Item().Text($"Reason: {refund.Reason}");
                }

                col.Item().Text("T = taxable item").FontSize(6).FontColor(Colors.Grey.Darken1);
                Centered(col, d.Footer);
            });
        })).GeneratePdf();
    }

    public static string Money(decimal value) =>
        value < 0 ? "-$" + (-value).ToString("0.00", CultureInfo.InvariantCulture) : "$" + value.ToString("0.00", CultureInfo.InvariantCulture);

    private static void Centered(ColumnDescriptor col, string? text)
    {
        if (!string.IsNullOrWhiteSpace(text))
        {
            col.Item().AlignCenter().Text(text);
        }
    }

    private static void Rule(ColumnDescriptor col) => col.Item().PaddingVertical(2).LineHorizontal(0.5f);

    private static void Pair(ColumnDescriptor col, string left, string right, bool bold = false, bool light = false) =>
        col.Item().Row(row =>
        {
            var l = row.RelativeItem().Text(left);
            var r = row.AutoItem().AlignRight().Text(right);
            if (bold)
            {
                l.Bold();
                r.Bold();
            }

            if (light)
            {
                l.FontColor(Colors.Grey.Darken2);
                r.FontColor(Colors.Grey.Darken2);
            }
        });
}

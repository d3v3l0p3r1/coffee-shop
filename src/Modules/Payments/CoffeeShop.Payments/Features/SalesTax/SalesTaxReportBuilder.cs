using System.Globalization;
using System.Text;
using CoffeeShop.Payments.Features.DayClose;

namespace CoffeeShop.Payments.Features.SalesTax;

/// <summary>Pure sums of closed Z reports into the period's sales tax report, and its CSV (T28).</summary>
internal static class SalesTaxReportBuilder
{
    public const string Uncategorized = "Uncategorized";

    /// <summary>
    /// The report of [<paramref name="from"/>, <paramref name="to"/>] from <paramref name="closed"/>, the Z reports in force;
    /// days after <paramref name="today"/> are not counted as missing; <paramref name="monthlyThreshold"/> is the taxable
    /// receipts per quarter at which NY moves the store to monthly filing.
    /// </summary>
    public static SalesTaxReport Build(
        Guid storeId, string? storeName, string? jurisdiction, DateOnly from, DateOnly to, IReadOnlyList<ZReport> closed, DateOnly today,
        decimal monthlyThreshold, DateTimeOffset generatedAt)
    {
        ArgumentNullException.ThrowIfNull(closed);
        var reports = closed.Where(z => z.BusinessDate >= from && z.BusinessDate <= to).OrderBy(z => z.BusinessDate).ToList();
        var closedDates = reports.Select(z => z.BusinessDate).ToHashSet();
        var missing = new List<DateOnly>();
        for (var date = from; date <= to && date <= today; date = date.AddDays(1))
        {
            if (!closedDates.Contains(date))
            {
                missing.Add(date);
            }
        }

        var days = reports.Select(z => new SalesTaxDay(
            z.BusinessDate, z.Version, z.Sales.GrossSales, z.Sales.Discounts, z.Sales.NetSales, z.Sales.TaxableSales, z.Sales.ExemptSales,
            z.Sales.TaxCollected, z.Refunds.TaxRefunded, z.NetTaxDue)).ToList();

        var exempt = reports.Sum(z => z.Sales.ExemptSales);
        var byCategory = reports.Where(z => z.Sales.ByCategory is not null)
            .SelectMany(z => z.Sales.ByCategory!)
            .GroupBy(c => c.TaxCategory, StringComparer.Ordinal)
            .Select(g => new SalesTaxCategory(g.Key, g.Sum(c => c.Exempt)))
            .Where(c => c.Amount != 0)
            .OrderBy(c => c.TaxCategory, StringComparer.Ordinal)
            .ToList();
        var uncategorized = reports.Where(z => z.Sales.ByCategory is null).Sum(z => z.Sales.ExemptSales);
        if (uncategorized != 0)
        {
            byCategory.Add(new SalesTaxCategory(Uncategorized, uncategorized));
        }

        var taxable = reports.Sum(z => z.Sales.TaxableSales);
        var warnings = new List<string>();
        if (missing.Count > 0)
        {
            warnings.Add($"{missing.Count} day(s) of the period are not closed and are not in the figures: {string.Join(", ", missing.Select(Day))}.");
        }

        if (to > today)
        {
            warnings.Add($"The period is not over: it ends {Day(to)}.");
        }

        if (taxable >= monthlyThreshold)
        {
            warnings.Add($"Taxable sales of {Money(taxable)} reached {Money(monthlyThreshold)}: New York moves the store to monthly filing. Tell the accountant.");
        }
        else if (taxable >= monthlyThreshold * 0.8m)
        {
            warnings.Add($"Taxable sales of {Money(taxable)} are near {Money(monthlyThreshold)}, where New York moves the store to monthly filing.");
        }

        var taxRefunded = reports.Sum(z => z.Refunds.TaxRefunded);
        return new SalesTaxReport(
            storeId,
            storeName,
            jurisdiction,
            from,
            to,
            to.DayNumber - from.DayNumber + 1,
            reports.Count,
            missing,
            reports.Sum(z => z.Sales.GrossSales),
            reports.Sum(z => z.Sales.Discounts),
            reports.Sum(z => z.Sales.NetSales),
            taxable,
            exempt,
            byCategory,
            reports.Sum(z => z.Sales.TaxCollected),
            taxRefunded,
            reports.Sum(z => z.Refunds.Amount - z.Refunds.TaxRefunded),
            reports.Sum(z => z.NetTaxDue),
            warnings,
            days,
            generatedAt);
    }

    /// <summary>
    /// The report as CSV for the accountant (UTF-8, CRLF): a <c>line,amount</c> summary, then one row per closed day.
    /// The same numbers as the JSON and the PDF.
    /// </summary>
    public static string Csv(SalesTaxReport r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var csv = new StringBuilder();
        void Row(string label, string value) => csv.Append(CultureInfo.InvariantCulture, $"{DayCloseEndpoints.Quote(label)},{DayCloseEndpoints.Quote(value)}\r\n");
        void Amount(string label, decimal value) => csv.Append(CultureInfo.InvariantCulture, $"{DayCloseEndpoints.Quote(label)},{Number(value)}\r\n");

        Row("line", "value");
        Row("store", r.StoreName ?? "");
        Row("jurisdiction", r.Jurisdiction ?? "");
        Row("from", Day(r.From));
        Row("to", Day(r.To));
        csv.Append(CultureInfo.InvariantCulture, $"days_in_period,{r.DaysInPeriod}\r\ndays_closed,{r.DaysClosed}\r\n");
        Amount("gross_sales", r.GrossSales);
        Amount("discounts", r.Discounts);
        Amount("net_sales", r.NetSales);
        Amount("taxable_sales", r.TaxableSales);
        Amount("exempt_sales", r.ExemptSales);
        foreach (var category in r.ExemptByCategory)
        {
            Amount($"exempt_sales:{category.TaxCategory}", category.Amount);
        }

        Amount("tax_collected", r.TaxCollected);
        Amount("tax_refunded", r.TaxRefunded);
        Amount("refunded_sales", r.RefundedSales);
        Amount("net_tax_due", r.NetTaxDue);
        csv.Append("\r\n");
        csv.Append("business_date,z_version,gross_sales,discounts,net_sales,taxable_sales,exempt_sales,tax_collected,tax_refunded,net_tax_due\r\n");
        foreach (var d in r.Days)
        {
            csv.Append(CultureInfo.InvariantCulture, $"{Day(d.BusinessDate)},{d.Version},{Number(d.GrossSales)},{Number(d.Discounts)},{Number(d.NetSales)},{Number(d.TaxableSales)},{Number(d.ExemptSales)},{Number(d.TaxCollected)},{Number(d.TaxRefunded)},{Number(d.NetTaxDue)}\r\n");
        }

        return csv.ToString();
    }

    /// <summary>NY sales tax quarters: Mar–May, Jun–Aug, Sep–Nov, Dec–Feb (the accountant to confirm).</summary>
    public static (DateOnly From, DateOnly To) QuarterOf(DateOnly date)
    {
        var startMonth = date.Month switch
        {
            >= 3 and <= 5 => 3,
            >= 6 and <= 8 => 6,
            >= 9 and <= 11 => 9,
            _ => 12,
        };
        var start = new DateOnly(date.Month <= 2 ? date.Year - 1 : date.Year, startMonth, 1);
        return (start, start.AddMonths(3).AddDays(-1));
    }

    private static string Number(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => "$" + value.ToString("#,##0.00", CultureInfo.InvariantCulture);

    private static string Day(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

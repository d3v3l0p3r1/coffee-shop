using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Payments.Features.SalesTax;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// The quarterly sales tax report (T28 acceptance 1–3): totals equal the sum of the Z reports on random days, exempt sales
/// by tax category, tax refunded subtracted, missing days and the monthly-filing threshold, the golden CSV, NY quarters.
/// </summary>
public sealed class SalesTaxReportBuilderTests
{
    private static readonly Guid Store = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(42)]
    [InlineData(2026)]
    public void The_totals_are_the_sums_of_the_Z_reports_on_random_days(int seed)
    {
        var random = new Random(seed);
        var (from, to) = (new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30));
        var days = new List<ZReport>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            if (random.Next(10) > 0)
            {
                days.Add(RandomDay(random, date));
            }
        }

        var r = SalesTaxReportBuilder.Build(Store, "Manhattan", "NY-NYC", from, to, days, to, 300_000m, At);

        Assert.Equal((91, days.Count, 91 - days.Count), (r.DaysInPeriod, r.DaysClosed, r.DaysNotClosed.Count));
        Assert.Equal(days.Sum(z => z.Sales.GrossSales), r.GrossSales);
        Assert.Equal(days.Sum(z => z.Sales.Discounts), r.Discounts);
        Assert.Equal(days.Sum(z => z.Sales.NetSales), r.NetSales);
        Assert.Equal(days.Sum(z => z.Sales.TaxableSales), r.TaxableSales);
        Assert.Equal(days.Sum(z => z.Sales.ExemptSales), r.ExemptSales);
        Assert.Equal(days.Sum(z => z.Sales.TaxCollected), r.TaxCollected);
        Assert.Equal(days.Sum(z => z.Refunds.TaxRefunded), r.TaxRefunded);
        Assert.Equal(days.Sum(z => z.NetTaxDue), r.NetTaxDue);
        Assert.Equal(r.TaxCollected - r.TaxRefunded, r.NetTaxDue);
        Assert.Equal(r.ExemptSales, r.ExemptByCategory.Sum(c => c.Amount));
        Assert.Equal(r.NetSales, r.Days.Sum(d => d.NetSales));
    }

    [Fact]
    public void The_golden_CSV_has_the_same_numbers_as_the_report()
    {
        ZReport[] days =
        [
            Day(new DateOnly(2026, 12, 1), 1, gross: 120.00m, discounts: 5.00m, taxable: 80.00m, exempt: 35.00m, tax: 7.10m, taxRefunded: 0.53m, refunded: 6.53m,
                [new ZCategory("PreparedFoodAndDrink", 80.00m, 10.00m), new ZCategory("PackagedGroceryFood", 0, 25.00m)]),
            Day(new DateOnly(2026, 12, 3), 2, gross: 50.00m, discounts: 0, taxable: 30.00m, exempt: 20.00m, tax: 2.66m, taxRefunded: 0, refunded: 0, byCategory: null),
        ];

        var r = SalesTaxReportBuilder.Build(Store, "Manhattan, NY", "NY-NYC", new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), days, new DateOnly(2026, 12, 3), 300_000m, At);

        Assert.Equal(
            "line,value\r\nstore,\"Manhattan, NY\"\r\njurisdiction,NY-NYC\r\nfrom,2026-12-01\r\nto,2027-02-28\r\ndays_in_period,90\r\ndays_closed,2\r\n"
            + "gross_sales,170.00\r\ndiscounts,5.00\r\nnet_sales,165.00\r\ntaxable_sales,110.00\r\nexempt_sales,55.00\r\n"
            + "exempt_sales:PackagedGroceryFood,25.00\r\nexempt_sales:PreparedFoodAndDrink,10.00\r\nexempt_sales:Uncategorized,20.00\r\n"
            + "tax_collected,9.76\r\ntax_refunded,0.53\r\nrefunded_sales,6.00\r\nnet_tax_due,9.23\r\n\r\n"
            + "business_date,z_version,gross_sales,discounts,net_sales,taxable_sales,exempt_sales,tax_collected,tax_refunded,net_tax_due\r\n"
            + "2026-12-01,1,120.00,5.00,115.00,80.00,35.00,7.10,0.53,6.57\r\n"
            + "2026-12-03,2,50.00,0.00,50.00,30.00,20.00,2.66,0.00,2.66\r\n",
            SalesTaxReportBuilder.Csv(r));
        Assert.Equal([new DateOnly(2026, 12, 2)], r.DaysNotClosed);
        Assert.Equal(2, r.Warnings.Count); // a missing day, and the period is not over
    }

    [Theory]
    [InlineData(239_999.99, 0)]
    [InlineData(240_000.00, 1)]
    [InlineData(300_000.00, 1)]
    public void Taxable_sales_near_300000_warn_about_monthly_filing(decimal taxable, int warnings)
    {
        var day = Day(new DateOnly(2026, 9, 1), 1, taxable, 0, taxable, 0, 0, 0, 0, []);

        var r = SalesTaxReportBuilder.Build(Store, null, null, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 1), [day], new DateOnly(2026, 9, 1), 300_000m, At);

        Assert.Equal(warnings, r.Warnings.Count(w => w.Contains("monthly filing", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData("2026-03-01", "2026-03-01", "2026-05-31")]
    [InlineData("2026-08-31", "2026-06-01", "2026-08-31")]
    [InlineData("2026-11-15", "2026-09-01", "2026-11-30")]
    [InlineData("2026-12-10", "2026-12-01", "2027-02-28")]
    [InlineData("2028-02-29", "2027-12-01", "2028-02-29")]
    public void NY_quarters_run_March_to_May_and_so_on(string date, string from, string to) =>
        Assert.Equal((DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)),
            SalesTaxReportBuilder.QuarterOf(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)));

    [Fact]
    public void The_PDF_renders()
    {
        var r = SalesTaxReportBuilder.Build(Store, "Manhattan", "NY-NYC", new DateOnly(2026, 9, 1), new DateOnly(2026, 11, 30), [RandomDay(new Random(1), new DateOnly(2026, 9, 1))], new DateOnly(2026, 11, 30), 300_000m, At);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(SalesTaxPdf.Render(r), 0, 4));
    }

    private static ZReport RandomDay(Random random, DateOnly date)
    {
        decimal Cents(int max) => random.Next(max * 100) / 100m;
        var taxable = Cents(3000);
        var prepared = Cents(200);
        var grocery = Cents(500);
        var discounts = Cents(50);
        var tax = decimal.Round(taxable * 0.08875m, 2, MidpointRounding.AwayFromZero);
        var taxRefunded = random.Next(4) == 0 ? Cents(5) : 0;
        var categories = random.Next(5) == 0 ? null : new List<ZCategory> { new("PreparedFoodAndDrink", taxable, prepared), new("PackagedGroceryFood", 0, grocery) };
        return Day(date, random.Next(1, 3), taxable + prepared + grocery + discounts, discounts, taxable, prepared + grocery, tax, taxRefunded, taxRefunded * 10, categories);
    }

    private static ZReport Day(
        DateOnly date, int version, decimal gross, decimal discounts, decimal taxable, decimal exempt, decimal tax, decimal taxRefunded, decimal refunded,
        IReadOnlyList<ZCategory>? byCategory) => new(
        Store, "Manhattan", date, version, At, At, "America/New_York", "USD", At,
        new ZSales(1, gross, discounts, taxable + exempt, taxable, exempt, tax, taxable + exempt + tax, byCategory),
        new ZPayments([], 0, 0, 0),
        new ZTips(0, 0, 0, []),
        new ZRefunds(refunded == 0 ? 0 : 1, refunded, taxRefunded, 0, refunded, [], 0),
        new ZCancellations(0, 0),
        new ZDrawers([], 0, 0, 0),
        new ZPsp(true, null, 0, 0, 0, []),
        tax - taxRefunded);
}

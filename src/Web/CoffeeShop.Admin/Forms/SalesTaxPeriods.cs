namespace CoffeeShop.Admin.Forms;

/// <summary>NY sales tax quarters (Mar–May, Jun–Aug, Sep–Nov, Dec–Feb; the accountant to confirm), as Payments uses them.</summary>
public static class SalesTaxPeriods
{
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

    /// <summary>The quarter of <paramref name="today"/> and the <paramref name="count"/> − 1 before it, newest first.</summary>
    public static IReadOnlyList<(DateOnly From, DateOnly To)> Recent(DateOnly today, int count = 8)
    {
        var quarters = new List<(DateOnly, DateOnly)>();
        var (from, _) = QuarterOf(today);
        for (var i = 0; i < count; i++)
        {
            quarters.Add(QuarterOf(from.AddMonths(-3 * i)));
        }

        return quarters;
    }

    public static string Label((DateOnly From, DateOnly To) period) =>
        $"{period.From.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)} – {period.To.ToString("MMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture)}";
}

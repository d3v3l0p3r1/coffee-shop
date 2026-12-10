using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.SalesTax;

/// <summary>
/// Sales tax figures of a period for the NY ST-100 (T28), the sum of the closed Z reports of its days (the version in
/// force). <c>ExemptByCategory</c> splits the exempt sales by tax category; <c>Uncategorized</c> is the exempt sales of
/// days closed before the split existed. <c>RefundedSales</c> is refunded money without its tax.
/// </summary>
internal sealed record SalesTaxReport(
    Guid StoreId,
    string? StoreName,
    string? Jurisdiction,
    DateOnly From,
    DateOnly To,
    int DaysInPeriod,
    int DaysClosed,
    IReadOnlyList<DateOnly> DaysNotClosed,
    decimal GrossSales,
    decimal Discounts,
    decimal NetSales,
    decimal TaxableSales,
    decimal ExemptSales,
    IReadOnlyList<SalesTaxCategory> ExemptByCategory,
    decimal TaxCollected,
    decimal TaxRefunded,
    decimal RefundedSales,
    decimal NetTaxDue,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<SalesTaxDay> Days,
    DateTimeOffset GeneratedAt);

internal sealed record SalesTaxCategory(string TaxCategory, decimal Amount);

/// <summary>One closed day as it enters the report: its Z report version and figures.</summary>
internal sealed record SalesTaxDay(
    DateOnly BusinessDate, int Version, decimal GrossSales, decimal Discounts, decimal NetSales, decimal TaxableSales, decimal ExemptSales,
    decimal TaxCollected, decimal TaxRefunded, decimal NetTaxDue);

/// <summary>The accountant's review of a period's report (T28): the note and the figures as they were when signed.</summary>
[Audited]
internal sealed class SalesTaxSignoff : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public DateOnly From { get; set; }
    public DateOnly To { get; set; }
    public string Note { get; set; } = "";
    public decimal TaxableSales { get; set; }
    public decimal NetTaxDue { get; set; }
    public Guid? SignedBy { get; set; }
    public DateTimeOffset SignedAt { get; set; }
}

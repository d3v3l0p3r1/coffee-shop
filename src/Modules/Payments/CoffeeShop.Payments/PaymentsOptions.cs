namespace CoffeeShop.Payments;

/// <summary>Section <c>Payments</c>.</summary>
internal sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>How far back a manager may enter a paper-slip cash sale (<c>recordedAt</c>); the same as Ordering's.</summary>
    public TimeSpan PaperSlipWindow { get; set; } = TimeSpan.FromHours(72);

    /// <summary>A card payment with no result after this is checked at the PSP and, if still open, cancelled (Timeout).</summary>
    public TimeSpan CardTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>How often the monitor looks for card payments past <see cref="CardTimeout"/> (timeout and lost webhooks).</summary>
    public TimeSpan MonitorInterval { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>A refund of a payment older than this needs an owner (T25, design choice).</summary>
    public TimeSpan RefundOwnerAfter { get; set; } = TimeSpan.FromDays(90);

    /// <summary>A refund above this (with the tip) needs an owner (T25, design choice).</summary>
    public decimal RefundOwnerAbove { get; set; } = 100.00m;

    /// <summary>The tax line's words before the rate on receipts (T26; wording to confirm with the accountant).</summary>
    public string TaxLabel { get; set; } = "NY sales tax";

    /// <summary>How often new receipts get their PDF rendered and stored.</summary>
    public TimeSpan ReceiptPdfInterval { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Taxable receipts per quarter at which New York moves a vendor to monthly filing (T28 warns at 80 %).</summary>
    public decimal SalesTaxMonthlyThreshold { get; set; } = 300_000m;
}

namespace CoffeeShop.Payments;

/// <summary>Section <c>Payments</c>.</summary>
internal sealed class PaymentsOptions
{
    public const string SectionName = "Payments";

    /// <summary>
    /// Development only (T20): <c>POST /api/payments/dev/simulate-success</c> records a payment without a reader (cash until
    /// T24, DevSeed's demo orders). The host refuses to start with it outside Development.
    /// </summary>
    public bool EnableDevStub { get; set; }

    /// <summary>A card payment with no result after this is checked at the PSP and, if still open, cancelled (Timeout).</summary>
    public TimeSpan CardTimeout { get; set; } = TimeSpan.FromSeconds(90);

    /// <summary>How often the monitor looks for card payments past <see cref="CardTimeout"/> (timeout and lost webhooks).</summary>
    public TimeSpan MonitorInterval { get; set; } = TimeSpan.FromSeconds(30);
}

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>
/// Everything a receipt shows, with every value final (the POS prints it as is, the PDF renders it). Amounts in the
/// order currency. A refund receipt lists the refunded items and the refunded amounts in the same fields.
/// </summary>
internal sealed record ReceiptDocument(
    string Kind,
    string ReceiptNumber,
    string? OriginalReceiptNumber,
    ReceiptStore Store,
    DateTimeOffset IssuedAt,
    string LocalTime,
    int OrderNumber,
    string? Cashier,
    string Mode,
    IReadOnlyList<ReceiptLine> Lines,
    decimal Subtotal,
    decimal Discounts,
    decimal TaxableSales,
    string TaxLabel,
    decimal Tax,
    decimal Total,
    ReceiptPayment Payment,
    decimal Tip,
    ReceiptRefund? Refund,
    string? Footer,
    string Currency);

/// <summary>The shop as printed: name, one-line address, phone, certificate of authority (if set).</summary>
internal sealed record ReceiptStore(string Name, string? Address, string? Phone, string? CertificateOfAuthority);

/// <summary>An item: <c>Taxable</c> prints the <b>T</b> marker.</summary>
internal sealed record ReceiptLine(int Quantity, string Name, string? Size, IReadOnlyList<ReceiptModifier> Modifiers, decimal Amount, bool Taxable);

/// <summary>A modifier with its price (0 when free).</summary>
internal sealed record ReceiptModifier(string Name, int Quantity, decimal Price);

/// <summary>
/// How it was paid (or refunded). Card: brand, last 4 and the PSP reference. Cash: the rounding (negative), the amount
/// paid, tendered and change.
/// </summary>
internal sealed record ReceiptPayment(
    string Method,
    string? CardBrand,
    string? CardLast4,
    string? PspReference,
    decimal CashRounding,
    decimal AmountPaid,
    decimal? Tendered,
    decimal? Change);

/// <summary>The refund on a refund receipt: amount with tax, the tax and the tip given back, and why.</summary>
internal sealed record ReceiptRefund(decimal Amount, decimal TaxRefunded, decimal TipRefunded, decimal Total, string Reason);

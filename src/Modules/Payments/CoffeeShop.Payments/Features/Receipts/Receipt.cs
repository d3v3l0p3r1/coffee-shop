using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.Receipts;

internal enum ReceiptKind
{
    Sale,
    Refund,
}

/// <summary>
/// A receipt (T26): issued in the transaction that settles a payment or a refund, so every paid order has one and the
/// numbers have no gaps. <c>Document</c> holds every printed value (jsonb); the PDF is rendered after the commit
/// (<see cref="ReceiptPdfWorker"/>) and kept 7 years. An email address is never stored.
/// </summary>
internal sealed class Receipt : IStoreScoped
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid OrderId { get; set; }
    public Guid PaymentId { get; set; }
    public Guid? RefundId { get; set; }

    /// <summary><c>&lt;storeCode&gt;-&lt;yyyy&gt;-&lt;000123&gt;</c>, gap-free per store and year.</summary>
    public string ReceiptNumber { get; set; } = "";

    public ReceiptKind Kind { get; set; }
    public string Document { get; set; } = "{}";
    public string? PdfBlobPath { get; set; }
    public ReceiptDelivery DeliveredVia { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The last receipt number of a store in a (local) year; the row lock makes numbering gap-free.</summary>
internal sealed class ReceiptCounter
{
    public Guid StoreId { get; set; }
    public int Year { get; set; }
    public int LastNumber { get; set; }
}

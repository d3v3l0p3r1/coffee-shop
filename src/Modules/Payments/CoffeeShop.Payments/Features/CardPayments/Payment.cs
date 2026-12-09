using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Persistence;

namespace CoffeeShop.Payments.Features.CardPayments;

internal enum PaymentStatus
{
    /// <summary>Saved, the reader not asked yet (or the start failed half way; a retry with the same id continues).</summary>
    Initiated,

    /// <summary>On the reader, waiting for the customer.</summary>
    Processing,
    Succeeded,
    Failed,
    Cancelled,
}

/// <summary>
/// One attempt to collect money for an order (a declined card and a retry are two payments). The id comes from the POS
/// and is the PSP idempotency key. Card data: brand and last 4 only.
/// </summary>
internal sealed class Payment : IStoreScoped, IAggregateRoot
{
    public Guid Id { get; set; }
    public Guid StoreId { get; set; }
    public Guid OrderId { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentStatus Status { get; set; }

    /// <summary>The order total this payment is for.</summary>
    public decimal AmountDue { get; set; }

    /// <summary>Money for the order, without the tip.</summary>
    public decimal AmountCollected { get; set; }

    /// <summary>Cash rounding (T24); 0 for cards.</summary>
    public decimal RoundingAdjustment { get; set; }

    public decimal TipAmount { get; set; }
    public string Currency { get; set; } = "USD";
    public string? PspReference { get; set; }
    public string? PspReaderId { get; set; }
    public Guid? TerminalId { get; set; }
    public string? CardBrand { get; set; }
    public string? CardLast4 { get; set; }
    public decimal? CashTendered { get; set; }
    public decimal? ChangeGiven { get; set; }
    public Guid? DrawerSessionId { get; set; }
    public Guid? StaffId { get; set; }

    /// <summary>The cashier's first name, for the receipt (T26).</summary>
    public string? StaffName { get; set; }

    public PaymentFailureReason? FailureReason { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }

    public bool IsOpen => Status is PaymentStatus.Initiated or PaymentStatus.Processing;
}

/// <summary>A PSP webhook as received: de-duplicated by event id. The payload keeps ids and the type only, never card data.</summary>
internal sealed class PspWebhookEvent
{
    public string EventId { get; set; } = "";
    public string Provider { get; set; } = "";
    public string Type { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; }
    public string Payload { get; set; } = "{}";
    public DateTimeOffset? ProcessedAt { get; set; }
}

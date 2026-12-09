using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Refunds;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>
/// Issues receipts (T26) in the caller's transaction, next to the payment or refund that succeeded: takes the next
/// number (the counter row stays locked until the commit, so numbers are gap-free and a rollback gives the number back),
/// builds the document and publishes <c>ReceiptIssued{DeliveredVia=None}</c>. The caller saves. Issuing twice for the
/// same payment or refund does nothing.
/// </summary>
internal sealed partial class ReceiptService(
    PaymentsDbContext db, IEventPublisher events, IOptions<PaymentsOptions> options, ILogger<ReceiptService> logger)
{
    public async Task IssueSaleAsync(Payment payment, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(payment);
        if (db.Receipts.Local.Any(r => r.PaymentId == payment.Id && r.Kind == ReceiptKind.Sale)
            || await db.Receipts.IgnoreQueryFilters().AnyAsync(r => r.PaymentId == payment.Id && r.Kind == ReceiptKind.Sale, ct))
        {
            return;
        }

        var order = await db.OrderSnapshots.IgnoreQueryFilters().SingleOrDefaultAsync(s => s.OrderId == payment.OrderId, ct);
        if (order is null)
        {
            LogNoOrder(logger, payment.OrderId);
            return;
        }

        var at = payment.CompletedAt ?? payment.CreatedAt;
        var store = await StoreAsync(payment.StoreId, ct);
        var number = await NextNumberAsync(payment.StoreId, store, at, ct);
        var document = ReceiptBuilder.Sale(number, store, order, LinesOf(order.Lines), payment, options.Value.TaxLabel, at);
        Add(new Receipt
        {
            Id = Guid.CreateVersion7(),
            StoreId = payment.StoreId,
            OrderId = payment.OrderId,
            PaymentId = payment.Id,
            ReceiptNumber = number,
            Kind = ReceiptKind.Sale,
            Document = JsonSerializer.Serialize(document, EventSerialization.Options),
            CreatedAt = at,
        }, order.CustomerId);
    }

    public async Task IssueRefundAsync(Refund refund, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(refund);
        if (db.Receipts.Local.Any(r => r.RefundId == refund.Id)
            || await db.Receipts.IgnoreQueryFilters().AnyAsync(r => r.RefundId == refund.Id, ct))
        {
            return;
        }

        var order = await db.OrderSnapshots.IgnoreQueryFilters().SingleOrDefaultAsync(s => s.OrderId == refund.OrderId, ct);
        var payment = await db.Payments.IgnoreQueryFilters().SingleOrDefaultAsync(p => p.Id == refund.PaymentId, ct);
        if (order is null || payment is null)
        {
            LogNoOrder(logger, refund.OrderId);
            return;
        }

        var original = await db.Receipts.IgnoreQueryFilters()
            .Where(r => r.PaymentId == payment.Id && r.Kind == ReceiptKind.Sale).Select(r => r.ReceiptNumber).FirstOrDefaultAsync(ct);
        var at = refund.CompletedAt ?? refund.CreatedAt;
        var store = await StoreAsync(refund.StoreId, ct);
        var number = await NextNumberAsync(refund.StoreId, store, at, ct);
        var document = ReceiptBuilder.ForRefund(
            number, original, store, order, LinesOf(order.Lines), payment, refund, RefundService.LinesOf(refund), options.Value.TaxLabel, at);
        Add(new Receipt
        {
            Id = Guid.CreateVersion7(),
            StoreId = refund.StoreId,
            OrderId = refund.OrderId,
            PaymentId = payment.Id,
            RefundId = refund.Id,
            ReceiptNumber = number,
            Kind = ReceiptKind.Refund,
            Document = JsonSerializer.Serialize(document, EventSerialization.Options),
            CreatedAt = at,
        }, order.CustomerId);
    }

    /// <summary>The store's receipt settings from its replica (defaults when Catalog's event has not arrived yet).</summary>
    public async Task<ReceiptStoreInfo> StoreAsync(Guid storeId, CancellationToken ct)
    {
        var replica = await db.StoreReplicas.AsNoTracking().SingleOrDefaultAsync(s => s.StoreId == storeId, ct);
        var settings = replica is null ? null : JsonSerializer.Deserialize<StoreSettingsChanged>(replica.Payload, EventSerialization.Options);
        return new ReceiptStoreInfo(
            settings?.Name ?? "Coffee shop", settings?.Code, settings?.Address, settings?.Phone, settings?.CertificateOfAuthority, settings?.ReceiptFooter,
            replica?.TimeZone ?? "UTC");
    }

    /// <summary><c>MAN1-2026-000123</c>: the store code (or the start of the store id) and the local year.</summary>
    private async Task<string> NextNumberAsync(Guid storeId, ReceiptStoreInfo store, DateTimeOffset at, CancellationToken ct)
    {
        var year = int.Parse(ReceiptBuilder.LocalTime(at, store.TimeZone)[..4], System.Globalization.CultureInfo.InvariantCulture);
        var next = (await db.Database.SqlQuery<int>($"""
            INSERT INTO receipt_counters (store_id, year, last_number) VALUES ({storeId}, {year}, 1)
            ON CONFLICT (store_id, year) DO UPDATE SET last_number = receipt_counters.last_number + 1
            RETURNING last_number AS "Value"
            """).ToListAsync(ct)).Single();
        var code = store.Code ?? storeId.ToString("N")[^6..].ToUpperInvariant();
        return $"{code}-{year}-{next:000000}";
    }

    private void Add(Receipt receipt, Guid? customerId)
    {
        db.Receipts.Add(receipt);
        events.Publish(receipt.OrderId.ToString(), new ReceiptIssued(receipt.Id, receipt.OrderId, receipt.ReceiptNumber, ReceiptDelivery.None, customerId)
        {
            StoreId = receipt.StoreId,
            OccurredAt = receipt.CreatedAt,
        });
    }

    private static List<OrderLine> LinesOf(string json) => JsonSerializer.Deserialize<List<OrderLine>>(json, EventSerialization.Options) ?? [];

    [LoggerMessage(Level = LogLevel.Warning, Message = "No receipt: order {OrderId} is not known to Payments")]
    private static partial void LogNoOrder(ILogger logger, Guid orderId);
}

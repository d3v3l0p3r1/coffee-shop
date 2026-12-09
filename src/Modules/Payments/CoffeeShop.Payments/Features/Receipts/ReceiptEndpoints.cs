using System.Globalization;
using System.Net.Mail;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>Body of <c>POST /receipts/{orderId}/deliver</c>: <c>receiptId</c> picks a refund receipt (default: the sale receipt).</summary>
internal sealed record DeliverReceiptRequest(ReceiptDelivery? Via, string? Email, Guid? ReceiptId);

/// <summary>A receipt with its document; <c>PdfUrl</c> is a 5-minute link (or the API's file route without blob storage).</summary>
internal sealed record ReceiptResponse(
    Guid Id, Guid OrderId, Guid? RefundId, string ReceiptNumber, ReceiptKind Kind, ReceiptDocument Document, string? PdfUrl,
    ReceiptDelivery DeliveredVia, DateTimeOffset CreatedAt);

/// <summary>Receipts (T26): read and reprint, print on the POS (the document) or email the PDF.</summary>
internal static partial class ReceiptEndpoints
{
    public const string Path = $"/api/{PaymentsModule.Name}/receipts";
    public const string FilePath = $"/api/{PaymentsModule.Name}/receipt-files";
    private static readonly TimeSpan LinkLifetime = TimeSpan.FromMinutes(5);

    public static void MapReceipts(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(Path).WithTags(PaymentsModule.Name).RequireAuthorization(CoffeeShopPolicies.Cashier);
        group.MapGet("/{orderId:guid}", ListAsync);
        group.MapPost("/{orderId:guid}/deliver", DeliverAsync);
        app.MapGet($"{FilePath}/{{id:guid}}", FileAsync).WithTags(PaymentsModule.Name).RequireAuthorization(CoffeeShopPolicies.Cashier);
    }

    /// <summary>The order's receipts, sale first then refunds; the PDF is rendered here if the worker has not yet.</summary>
    private static async Task<IResult> ListAsync(
        Guid orderId, PaymentsDbContext db, ReceiptFiles files, IReceiptStore store, ILoggerFactory loggers, CancellationToken ct)
    {
        var receipts = await db.Receipts.Where(r => r.OrderId == orderId).OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).ToListAsync(ct);
        var answer = new List<ReceiptResponse>();
        foreach (var receipt in receipts)
        {
            answer.Add(await ResponseAsync(receipt, files, store, loggers, ct));
        }

        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(answer);
    }

    /// <summary>
    /// Print: answers the document for the POS to print. Email: sends the PDF to the address given; the address is not
    /// stored, logged or published. 404 before the order has a receipt.
    /// </summary>
    private static async Task<IResult> DeliverAsync(
        Guid orderId, DeliverReceiptRequest body, PaymentsDbContext db, ReceiptFiles files, IReceiptStore store, IReceiptEmailSender email,
        TimeProvider clock, ILoggerFactory loggers, CancellationToken ct)
    {
        if (body.Via is not (ReceiptDelivery.Print or ReceiptDelivery.Email))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["via"] = ["Print or Email."] });
        }

        if (body.Via == ReceiptDelivery.Email && !IsEmail(body.Email))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["A valid email address is required."] });
        }

        var receipt = await db.Receipts
            .Where(r => r.OrderId == orderId && (body.ReceiptId == null ? r.Kind == ReceiptKind.Sale : r.Id == body.ReceiptId))
            .OrderBy(r => r.CreatedAt).FirstOrDefaultAsync(ct);
        if (receipt is null)
        {
            return TypedResults.Problem("This order has no receipt yet.", statusCode: StatusCodes.Status404NotFound);
        }

        if (body.Via == ReceiptDelivery.Email)
        {
            var document = ReceiptFiles.DocumentOf(receipt);
            try
            {
                var pdf = await files.ReadPdfAsync(receipt, ct);
                await email.SendAsync(new ReceiptEmail(
                    body.Email!.Trim(),
                    $"Your receipt {receipt.ReceiptNumber} from {document.Store.Name}",
                    string.Create(CultureInfo.InvariantCulture, $"Thank you for your order #{document.OrderNumber}. Your receipt {receipt.ReceiptNumber} ({ReceiptPdf.Money(document.Total)}) is attached."),
                    $"{receipt.ReceiptNumber}.pdf",
                    pdf),
                    ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogEmailFailed(loggers.CreateLogger(typeof(ReceiptEndpoints)), ex.GetType().Name, receipt.ReceiptNumber);
                return TypedResults.Problem("The email could not be sent. Try again or print the receipt.", statusCode: StatusCodes.Status502BadGateway);
            }
        }

        receipt.DeliveredVia = body.Via.Value;
        receipt.DeliveredAt = clock.GetUtcNow();
        var response = await ResponseAsync(receipt, files, store, loggers, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.Ok(response);
    }

    /// <summary>The PDF, streamed (reprint without blob storage).</summary>
    private static async Task<IResult> FileAsync(Guid id, PaymentsDbContext db, ReceiptFiles files, CancellationToken ct)
    {
        if (await db.Receipts.SingleOrDefaultAsync(r => r.Id == id, ct) is not { } receipt)
        {
            return TypedResults.NotFound();
        }

        var pdf = await files.ReadPdfAsync(receipt, ct);
        await db.SaveChangesAsync(ct);
        return TypedResults.File(pdf, "application/pdf", $"{receipt.ReceiptNumber}.pdf");
    }

    private static async Task<ReceiptResponse> ResponseAsync(Receipt receipt, ReceiptFiles files, IReceiptStore store, ILoggerFactory loggers, CancellationToken ct)
    {
        string? url = null;
        try
        {
            await files.EnsurePdfAsync(receipt, ct);
            url = (await store.ReadUrlAsync(receipt.PdfBlobPath!, LinkLifetime, ct))?.ToString() ?? $"{FilePath}/{receipt.Id}";
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogPdfUnavailable(loggers.CreateLogger(typeof(ReceiptEndpoints)), ex, receipt.ReceiptNumber);
        }

        return new ReceiptResponse(
            receipt.Id, receipt.OrderId, receipt.RefundId, receipt.ReceiptNumber, receipt.Kind, ReceiptFiles.DocumentOf(receipt), url,
            receipt.DeliveredVia, receipt.CreatedAt);
    }

    private static bool IsEmail(string? value) =>
        value is { Length: > 3 and <= 254 } && MailAddress.TryCreate(value.Trim(), out var address) && address.Address == value.Trim() && address.Host.Contains('.', StringComparison.Ordinal);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Receipt {ReceiptNumber} could not be emailed ({Error})")]
    private static partial void LogEmailFailed(ILogger logger, string error, string receiptNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The PDF of receipt {ReceiptNumber} is not available yet")]
    private static partial void LogPdfUnavailable(ILogger logger, Exception exception, string receiptNumber);
}

using System.Text.Json;
using CoffeeShop.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CoffeeShop.Payments.Features.Receipts;

/// <summary>Renders a receipt's PDF and stores it once (<c>pdf_blob_path</c> set); the caller saves.</summary>
internal sealed class ReceiptFiles(IReceiptStore store)
{
    public static string PathOf(Receipt receipt)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        return $"{receipt.StoreId}/{receipt.ReceiptNumber.Split('-')[^2]}/{receipt.ReceiptNumber}.pdf";
    }

    public static ReceiptDocument DocumentOf(Receipt receipt) =>
        JsonSerializer.Deserialize<ReceiptDocument>(receipt.Document, EventSerialization.Options)!;

    public async Task EnsurePdfAsync(Receipt receipt, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (receipt.PdfBlobPath is not null)
        {
            return;
        }

        var path = PathOf(receipt);
        await store.SaveAsync(path, ReceiptPdf.Render(DocumentOf(receipt)), ct);
        receipt.PdfBlobPath = path;
    }

    public async Task<byte[]> ReadPdfAsync(Receipt receipt, CancellationToken ct)
    {
        await EnsurePdfAsync(receipt, ct);
        await using var stream = await store.OpenAsync(receipt.PdfBlobPath!, ct) ?? throw new InvalidOperationException($"Receipt PDF {receipt.PdfBlobPath} is missing.");
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy, ct);
        return copy.ToArray();
    }
}

/// <summary>
/// Renders and stores the PDFs of new receipts after their transaction commits (every <see cref="PaymentsOptions.ReceiptPdfInterval"/>,
/// up to 20 at a time). Delivery and reprint render on demand when the worker has not got there yet.
/// </summary>
internal sealed partial class ReceiptPdfWorker(
    IServiceScopeFactory scopes, IOptions<PaymentsOptions> options, TimeProvider clock, ILogger<ReceiptPdfWorker> logger) : BackgroundService
{
    /// <summary>One pass; returns how many PDFs were stored (tests call it directly).</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var files = scope.ServiceProvider.GetRequiredService<ReceiptFiles>();
        var pending = await db.Receipts.IgnoreQueryFilters().Where(r => r.PdfBlobPath == null).OrderBy(r => r.CreatedAt).Take(20).ToListAsync(ct);
        foreach (var receipt in pending)
        {
            try
            {
                await files.EnsurePdfAsync(receipt, ct);
                await db.SaveChangesAsync(ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRenderFailed(logger, ex, receipt.ReceiptNumber);
            }
        }

        return pending.Count;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.ReceiptPdfInterval, clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogPassFailed(logger, ex);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not store the PDF of receipt {ReceiptNumber}")]
    private static partial void LogRenderFailed(ILogger logger, Exception exception, string receiptNumber);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Receipt PDF pass failed")]
    private static partial void LogPassFailed(ILogger logger, Exception exception);
}

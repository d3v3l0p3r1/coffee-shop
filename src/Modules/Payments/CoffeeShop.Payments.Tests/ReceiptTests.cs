using System.Net;
using Azure.Storage.Blobs;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Payments.Contracts.Events;
using CoffeeShop.Payments.Features.CardPayments;
using CoffeeShop.Payments.Features.Receipts;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Azurite;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// Receipts end to end (T26 acceptance 1, 2, 4 and the storage part of 5): issued with the payment, gap-free numbers
/// under parallel payments, print and email delivery, no email address kept anywhere, refund receipts, the PDF worker,
/// and blob storage with a read link (Azurite).
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ReceiptTests(PaymentsApp app)
{
    private const string Receipts = "/api/payments/receipts";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cash_sale_gets_a_numbered_receipt_with_the_cashier_and_a_PDF()
    {
        var (storeId, code) = await StoreAsync();
        var staffId = Guid.CreateVersion7();
        app.Catalog.Names[staffId] = "Ana Lopez";
        var device = TestCaller.Device(storeId);
        var cashier = await device.WithStaffAsync(app.Tokens, staffId, CoffeeShopRoles.Cashier, Ct);
        await OpenDrawerAsync(cashier);
        var orderId = await app.OrderAsync(storeId, 20.53m);
        await PayCashAsync(cashier, orderId, 25m);

        using var listed = await app.SendAsync(cashier, HttpMethod.Get, $"{Receipts}/{orderId}");
        var receipt = Assert.Single((await PaymentsApp.ReadAsync(listed)).EnumerateArray());
        var number = receipt.GetProperty("receiptNumber").GetString()!;
        Assert.Equal($"{code}-{app.Clock.GetUtcNow().Year}-000001", number);
        var document = receipt.GetProperty("document");
        Assert.Equal(("Ana", "TO GO", -0.03m, 20.53m), (document.GetProperty("cashier").GetString(), document.GetProperty("mode").GetString(),
            document.GetProperty("payment").GetProperty("cashRounding").GetDecimal(), document.GetProperty("total").GetDecimal()));
        Assert.Equal(("Test shop", "(212) 555-0100"), (document.GetProperty("store").GetProperty("name").GetString(), document.GetProperty("store").GetProperty("phone").GetString()));

        using var pdf = await app.SendAsync(cashier, HttpMethod.Get, receipt.GetProperty("pdfUrl").GetString()!);
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(await pdf.Content.ReadAsByteArrayAsync(Ct), 0, 4), StringComparison.Ordinal);

        await using var scope = app.Scope(storeId);
        var issued = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().ShouldHavePublishedAsync<ReceiptIssued>(orderId.ToString(), Ct);
        Assert.Equal((number, ReceiptDelivery.None), (issued.ReceiptNumber, issued.DeliveredVia));
    }

    [Fact]
    public async Task Receipt_numbers_are_unique_and_gap_free_under_parallel_payments()
    {
        var (storeId, code) = await StoreAsync();
        var registers = new List<TestCaller>();
        for (var i = 0; i < 4; i++)
        {
            var cashier = await app.CashierAsync(storeId);
            await OpenDrawerAsync(cashier);
            registers.Add(cashier);
        }

        var orders = new List<(TestCaller Cashier, Guid OrderId)>();
        foreach (var cashier in registers)
        {
            for (var i = 0; i < 5; i++)
            {
                orders.Add((cashier, await app.OrderAsync(storeId, 3.10m + i)));
            }
        }

        await Task.WhenAll(registers.Select(async cashier =>
        {
            foreach (var (_, orderId) in orders.Where(o => o.Cashier == cashier))
            {
                await PayCashAsync(cashier, orderId, 10m);
            }
        }));

        await using var scope = app.Scope(storeId);
        var numbers = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Receipts.Select(r => r.ReceiptNumber).ToListAsync(Ct);
        var year = app.Clock.GetUtcNow().Year;
        Assert.Equal(Enumerable.Range(1, 20).Select(n => $"{code}-{year}-{n:000000}"), numbers.Order());
    }

    [Fact]
    public async Task Print_answers_the_document_and_email_sends_the_PDF_without_keeping_the_address()
    {
        var (storeId, _) = await StoreAsync();
        var cashier = await app.CashierAsync(storeId);
        await OpenDrawerAsync(cashier);
        var orderId = await app.OrderAsync(storeId, 7.25m);
        await PayCashAsync(cashier, orderId, 10m);
        var address = $"guest.{Guid.CreateVersion7():N}@example.com";

        using var printed = await app.SendAsync(cashier, HttpMethod.Post, $"{Receipts}/{orderId}/deliver", new { via = "Print" });
        using var invalid = await app.SendAsync(cashier, HttpMethod.Post, $"{Receipts}/{orderId}/deliver", new { via = "Email", email = "not-an-address" });
        using var emailed = await app.SendAsync(cashier, HttpMethod.Post, $"{Receipts}/{orderId}/deliver", new { via = "Email", email = address });
        using var none = await app.SendAsync(cashier, HttpMethod.Post, $"{Receipts}/{Guid.CreateVersion7()}/deliver", new { via = "Print" });

        Assert.Equal(7.25m, (await PaymentsApp.ReadAsync(printed)).GetProperty("document").GetProperty("total").GetDecimal());
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.True(emailed.StatusCode == HttpStatusCode.OK, await emailed.Content.ReadAsStringAsync(Ct));
        Assert.Equal("Email", (await PaymentsApp.ReadAsync(emailed)).GetProperty("deliveredVia").GetString());
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        var sent = Assert.Single(app.Emails.Sent, e => e.To == address);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(sent.Pdf, 0, 4), StringComparison.Ordinal);
        Assert.EndsWith(".pdf", sent.FileName, StringComparison.Ordinal);

        // The address is nowhere: no table of the schema (receipts, outbox, audit log, ...) and no log line.
        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        var tables = await db.Database.SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'payments' AND table_type = 'BASE TABLE'").ToListAsync(Ct);
        Assert.Contains("receipts", tables);
        foreach (var table in tables)
        {
#pragma warning disable EF1002 // table names come from information_schema, the address is a parameter
            var hits = await db.Database.SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM payments.\"{table}\" t WHERE t::text ILIKE {{0}}", $"%{address}%").ToListAsync(Ct);
#pragma warning restore EF1002
            Assert.True(hits.Single() == 0, $"{table} holds the email address");
        }

        Assert.DoesNotContain(app.Logs, l => l.Contains(address, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_card_sale_settled_by_webhook_and_its_refund_both_get_receipts_and_PDFs()
    {
        var (storeId, code) = await StoreAsync();
        var managerStaff = Guid.CreateVersion7();
        app.Catalog.Names[managerStaff] = "Mia";
        var device = TestCaller.Device(storeId);
        var cashier = await device.WithStaffAsync(app.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        var manager = cashier with { StaffToken = (await app.Tokens.IssueAsync(managerStaff, CoffeeShopRoles.Manager, storeId, device.ObjectId, Ct)).Token };
        var terminalId = await app.TerminalAsync(storeId);
        var orderId = await app.OrderAsync(storeId, 9.18m); // .18: an 18 % tip on the reader
        var paymentId = Guid.CreateVersion7();
        (await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/terminal-payments", new { paymentId, orderId, terminalId })).EnsureSuccessStatusCode();
        Assert.Equal(PaymentStatus.Succeeded, (await app.PaymentAsync(storeId, paymentId, p => p.Status != PaymentStatus.Processing)).Status);

        var refundId = Guid.CreateVersion7();
        using var refunded = await app.SendAsync(manager, HttpMethod.Post, "/api/payments/refunds", new { refundId, orderId, reason = "Spilled" });
        Assert.Equal(HttpStatusCode.Created, refunded.StatusCode);
        var receipts = await ReceiptsAsync(storeId, orderId, count: 2);

        var sale = receipts.Single(r => r.Kind == ReceiptKind.Sale);
        var refund = receipts.Single(r => r.Kind == ReceiptKind.Refund);
        var saleDocument = ReceiptFiles.DocumentOf(sale);
        Assert.Equal(("Card", "4242"), (saleDocument.Payment.Method, saleDocument.Payment.CardLast4));
        Assert.True(saleDocument.Tip > 0);
        var refundDocument = ReceiptFiles.DocumentOf(refund);
        Assert.Equal((sale.ReceiptNumber, "Mia", 9.18m, refundId), (refundDocument.OriginalReceiptNumber, refundDocument.Cashier, refundDocument.Total, refund.RefundId!.Value));
        Assert.StartsWith($"{code}-", refund.ReceiptNumber, StringComparison.Ordinal);

        while (await app.PdfWorker.RunOnceAsync(Ct) > 0)
        {
            // other tests' receipts are rendered too, 20 at a time
        }

        await using var scope = app.Scope(storeId);
        var stored = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Receipts.Where(r => r.OrderId == orderId).Select(r => r.PdfBlobPath).ToListAsync(Ct);
        Assert.All(stored, path => Assert.StartsWith($"{storeId}/{app.Clock.GetUtcNow().Year}/{code}-", path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Blob_storage_keeps_the_PDF_and_gives_a_short_read_link()
    {
        await using var azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.35.0").WithInMemoryPersistence().WithCommand("--skipApiVersionCheck").Build();
        await azurite.StartAsync(Ct);
        var container = new BlobContainerClient(azurite.GetConnectionString(), BlobReceiptStore.ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: Ct);
        var store = new BlobReceiptStore(container, TimeProvider.System);
        var pdf = "%PDF-1.7 test"u8.ToArray();

        await store.SaveAsync("store/2026/MAN1-2026-000001.pdf", pdf, Ct);
        await using (var read = await store.OpenAsync("store/2026/MAN1-2026-000001.pdf", Ct))
        {
            using var copy = new MemoryStream();
            await read!.CopyToAsync(copy, Ct);
            Assert.Equal(pdf, copy.ToArray());
        }

        var url = await store.ReadUrlAsync("store/2026/MAN1-2026-000001.pdf", TimeSpan.FromMinutes(5), Ct);
        Assert.Contains("sig=", url!.Query, StringComparison.Ordinal);
        Assert.Contains("sp=r", url.Query, StringComparison.Ordinal);
        using var http = new HttpClient();
        Assert.Equal(pdf, await http.GetByteArrayAsync(url, Ct));
        Assert.Null(await store.OpenAsync("store/2026/missing.pdf", Ct));
    }

    private async Task<(Guid StoreId, string Code)> StoreAsync()
    {
        var storeId = Guid.CreateVersion7();
        var code = $"T{Guid.CreateVersion7().ToString("N")[^6..].ToUpperInvariant()}";
        await app.DeliverAsync<StoreSettingsChanged, StoreSettingsChangedHandler>(new StoreSettingsChanged(
            "Test shop", "America/New_York", "USD", [], [], CashMaxBill: 100m, CashRoundingIncrement: 0.05m, null, "Thank you!", new TimeOnly(4, 0), Version: 1,
            Code: code, Address: "12 Main St, New York, NY 10001", Phone: "(212) 555-0100")
        { StoreId = storeId });
        return (storeId, code);
    }

    private async Task OpenDrawerAsync(TestCaller cashier)
    {
        using var opened = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/drawer-sessions", new { id = Guid.CreateVersion7(), openingFloat = 50m });
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
    }

    private async Task PayCashAsync(TestCaller cashier, Guid orderId, decimal tendered)
    {
        using var paid = await app.SendAsync(cashier, HttpMethod.Post, "/api/payments/cash-payments", new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = tendered });
        Assert.True(paid.StatusCode == HttpStatusCode.Created, await paid.Content.ReadAsStringAsync(Ct));
    }

    private async Task<List<Receipt>> ReceiptsAsync(Guid storeId, Guid orderId, int count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            await using (var scope = app.Scope(storeId))
            {
                var receipts = await scope.ServiceProvider.GetRequiredService<PaymentsDbContext>().Receipts.AsNoTracking().Where(r => r.OrderId == orderId).ToListAsync(Ct);
                if (receipts.Count >= count || DateTime.UtcNow > deadline)
                {
                    return receipts;
                }
            }

            await Task.Delay(50, Ct);
        }
    }
}

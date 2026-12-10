using System.Net;
using System.Text;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Payments.Features.DayClose;
using CoffeeShop.Payments.Features.Stores;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeShop.Payments.Tests;

/// <summary>
/// The sales tax report API (T28) on seeded Z reports: only the version in force of each closed day, only this store;
/// JSON, CSV and PDF with the same numbers; the accountant's sign-off by an owner.
/// </summary>
[Collection(PaymentsAppCollection.Name)]
[Trait("Category", "Integration")]
public sealed class SalesTaxTests(PaymentsApp app)
{
    private const string Report = "/api/payments/reports/sales-tax";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_report_sums_the_closed_days_in_force_and_the_exports_agree()
    {
        var storeId = Guid.CreateVersion7();
        await app.DeliverAsync<StoreSettingsChanged, StoreSettingsChangedHandler>(new StoreSettingsChanged(
            "Manhattan", "America/New_York", "USD", [], [], 100m, 0.05m, null, null, new TimeOnly(4, 0), Version: 1, TaxJurisdiction: "NY-NYC")
        { StoreId = storeId });
        await SeedAsync(storeId, new DateOnly(2026, 9, 1), 1, DayCloseStatus.Superseded, taxable: 999m, exempt: 999m); // reopened: not counted
        await SeedAsync(storeId, new DateOnly(2026, 9, 1), 2, DayCloseStatus.Closed, taxable: 100.00m, exempt: 20.00m);
        await SeedAsync(storeId, new DateOnly(2026, 9, 2), 1, DayCloseStatus.Closed, taxable: 50.00m, exempt: 0m, taxRefunded: 0.44m);
        await SeedAsync(storeId, new DateOnly(2026, 12, 1), 1, DayCloseStatus.Closed, taxable: 70.00m, exempt: 0m); // next quarter
        await SeedAsync(Guid.CreateVersion7(), new DateOnly(2026, 9, 1), 1, DayCloseStatus.Closed, taxable: 500m, exempt: 0m); // another store
        var manager = TestCaller.User(CoffeeShopRoles.Manager, storeId);

        using var json = await app.SendAsync(manager, HttpMethod.Get, $"{Report}?from=2026-09-01&to=2026-11-30");
        var r = await PaymentsApp.ReadAsync(json);
        Assert.Equal(("NY-NYC", 91, 2), (r.GetProperty("jurisdiction").GetString(), r.GetProperty("daysInPeriod").GetInt32(), r.GetProperty("daysClosed").GetInt32()));
        Assert.Equal((150.00m, 20.00m, 13.32m, 0.44m, 12.88m), (Dec(r, "taxableSales"), Dec(r, "exemptSales"), Dec(r, "taxCollected"), Dec(r, "taxRefunded"), Dec(r, "netTaxDue")));
        Assert.Equal(["PackagedGroceryFood 20.00"], r.GetProperty("exemptByCategory").EnumerateArray().Select(c => $"{c.GetProperty("taxCategory").GetString()} {c.GetProperty("amount").GetDecimal():0.00}"));
        Assert.Equal([2, 1], r.GetProperty("days").EnumerateArray().Select(d => d.GetProperty("version").GetInt32()));

        using var csv = await app.SendAsync(manager, HttpMethod.Get, $"{Report}?from=2026-09-01&to=2026-11-30&format=csv");
        var text = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Ct));
        Assert.Contains("taxable_sales,150.00\r\n", text, StringComparison.Ordinal);
        Assert.Contains("net_tax_due,12.88\r\n", text, StringComparison.Ordinal);
        Assert.Contains("exempt_sales:PackagedGroceryFood,20.00\r\n", text, StringComparison.Ordinal);

        using var pdf = await app.SendAsync(manager, HttpMethod.Get, $"{Report}?from=2026-09-01&to=2026-11-30&format=pdf");
        Assert.Equal("application/pdf", pdf.Content.Headers.ContentType?.MediaType);

        using var bad = await app.SendAsync(manager, HttpMethod.Get, $"{Report}?from=2026-09-01");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        using var byCashier = await app.SendAsync(TestCaller.User(CoffeeShopRoles.Cashier, storeId), HttpMethod.Get, Report);
        Assert.Equal(HttpStatusCode.Forbidden, byCashier.StatusCode);
    }

    [Fact]
    public async Task Only_an_owner_records_the_accountants_sign_off_with_the_figures_signed()
    {
        var storeId = Guid.CreateVersion7();
        await SeedAsync(storeId, new DateOnly(2026, 6, 1), 1, DayCloseStatus.Closed, taxable: 10.00m, exempt: 0m);
        var body = new { from = "2026-06-01", to = "2026-08-31", note = "Reviewed by J. Smith, CPA" };

        using var byManager = await app.SendAsync(TestCaller.User(CoffeeShopRoles.Manager, storeId), HttpMethod.Post, $"{Report}/signoffs", body);
        Assert.Equal(HttpStatusCode.Forbidden, byManager.StatusCode);
        var owner = TestCaller.User(CoffeeShopRoles.Owner, storeId);
        using var noNote = await app.SendAsync(owner, HttpMethod.Post, $"{Report}/signoffs", body with { note = "" });
        Assert.Equal(HttpStatusCode.BadRequest, noNote.StatusCode);
        using var signed = await app.SendAsync(owner, HttpMethod.Post, $"{Report}/signoffs", body);
        Assert.Equal(HttpStatusCode.Created, signed.StatusCode);

        using var list = await app.SendAsync(TestCaller.User(CoffeeShopRoles.Manager, storeId), HttpMethod.Get, $"{Report}/signoffs?from=2026-06-01&to=2026-08-31");
        var signoff = Assert.Single((await PaymentsApp.ReadAsync(list)).EnumerateArray());
        Assert.Equal(("Reviewed by J. Smith, CPA", 10.00m, 0.89m), (signoff.GetProperty("note").GetString(), signoff.GetProperty("taxableSales").GetDecimal(), signoff.GetProperty("netTaxDue").GetDecimal()));
    }

    private async Task SeedAsync(Guid storeId, DateOnly date, int version, DayCloseStatus status, decimal taxable, decimal exempt, decimal taxRefunded = 0)
    {
        var tax = decimal.Round(taxable * 0.08875m, 2, MidpointRounding.AwayFromZero);
        var at = DateTimeOffset.UtcNow;
        var report = new ZReport(
            storeId, "Manhattan", date, version, at, at, "America/New_York", "USD", at,
            new ZSales(1, taxable + exempt, 0, taxable + exempt, taxable, exempt, tax, taxable + exempt + tax, [new ZCategory("PreparedFoodAndDrink", taxable, 0), new ZCategory("PackagedGroceryFood", 0, exempt)]),
            new ZPayments([], 0, 0, 0), new ZTips(0, 0, 0, []), new ZRefunds(0, taxRefunded * 10, taxRefunded, 0, taxRefunded * 10, [], 0),
            new ZCancellations(0, 0), new ZDrawers([], 0, 0, 0), new ZPsp(true, null, 0, 0, 0, []), tax - taxRefunded);
        await using var scope = app.Scope(storeId);
        var db = scope.ServiceProvider.GetRequiredService<PaymentsDbContext>();
        db.DayCloses.Add(new DayClose
        {
            Id = Guid.CreateVersion7(),
            StoreId = storeId,
            BusinessDate = date,
            Version = version,
            Status = status,
            Document = JsonSerializer.Serialize(report, DayCloseService.Json),
            ClosedAt = at,
        });
        await db.SaveChangesAsync(Ct);
    }

    private static decimal Dec(JsonElement e, string name) => e.GetProperty(name).GetDecimal();
}

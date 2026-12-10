using System.Net;
using Bunit;
using CoffeeShop.Admin.Auth;
using CoffeeShop.Admin.Pages;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace CoffeeShop.Admin.Tests;

/// <summary>The back-office day close page (T27): live figures and blockers, the close, an owner's reopen, PDF and tips downloads.</summary>
public sealed class DayCloseTests : BunitContext
{
    private static readonly DateOnly Day = new(2026, 12, 9);
    private readonly FakeApi _api = new();
    private DayPreview _preview = Preview(["1 cash drawer(s) still open: count and close them first."]);
    private DayCloseInfo? _closed;

    public DayCloseTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Client);
        _api.Respond = (request, _) => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/api/payments/day-closes/preview") => FakeApi.Json(_preview with { Closed = _closed }),
            ("GET", "/api/payments/day-closes") => FakeApi.Json(_closed is null ? Array.Empty<DayCloseInfo>() : [_closed]),
            ("POST", "/api/payments/day-closes") => FakeApi.Json(_closed = Closed(_preview.Report), HttpStatusCode.Created),
            ("POST", var p) when p.EndsWith("/reopen", StringComparison.Ordinal) => FakeApi.Json(Closed(_preview.Report) with { Status = "Superseded" }),
            ("GET", var p) when p.EndsWith(".pdf", StringComparison.Ordinal) => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("%PDF"u8.ToArray()) },
            ("GET", "/api/payments/exports/tips") => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("business_date,staff_id\r\n") },
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    [Fact]
    public void A_manager_sees_the_live_figures_and_closes_the_day_once_nothing_blocks_it()
    {
        Services.AddSingleton<IAdminSession>(new FakeSession(AdminRoles.Manager));
        var page = Render<DayClose>();

        page.WaitForAssertion(() => Assert.Contains("drawer", page.Find("[data-test=day-blocker]").TextContent, StringComparison.Ordinal));
        Assert.True(page.Find("[data-test=day-close]").HasAttribute("disabled"));
        Assert.Equal("$1.77", page.Find("[data-test=z-tax]").TextContent);
        Assert.Equal("-$0.17", page.Find("[data-test=z-variance]").TextContent);

        _preview = Preview([]);
        page.Find("[data-test=day-show]").Click();
        page.WaitForAssertion(() => Assert.False(page.Find("[data-test=day-close]").HasAttribute("disabled")));
        page.Find("[data-test=day-close]").Click();

        page.WaitForAssertion(() => Assert.Contains("version 1", page.Find("[data-test=day-closed]").TextContent, StringComparison.Ordinal));
        Assert.Contains("\"businessDate\":\"2026-12-09\"", Assert.Single(_api.Calls, c => c.Method == HttpMethod.Post).Body, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-test=day-reopen]")); // owners only
    }

    [Fact]
    public void An_owner_reopens_a_closed_day_with_a_reason_and_downloads_the_PDF_and_tips()
    {
        Services.AddSingleton<IAdminSession>(new FakeSession(AdminRoles.Owner));
        _preview = Preview([]);
        _closed = Closed(_preview.Report);
        var page = Render<DayClose>();

        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-test=day-reopen]")));
        page.Find("[data-test=day-pdf]").Click();
        page.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "coffeeShopDownload" && (string)i.Arguments[0]! == "z-report-2026-12-09-v1.pdf"));

        page.Find("input[data-test=day-reopen-reason]").Input("Paper slip found");
        page.Find("[data-test=day-reopen]").Click();
        page.WaitForAssertion(() => Assert.Contains(_api.Calls, c => c.Path.EndsWith("/reopen", StringComparison.Ordinal) && c.Body!.Contains("Paper slip found", StringComparison.Ordinal)));

        page.Find("[data-test=tips-download]").Click();
        page.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "coffeeShopDownload" && (string)i.Arguments[0]! == "tips-2026-11-26-2026-12-09.csv"));
    }

    private static DayCloseInfo Closed(ZReport report) =>
        new(Guid.CreateVersion7(), Day, 1, "Closed", DateTimeOffset.UtcNow, Guid.CreateVersion7(), null, null, null, report);

    internal static DayPreview Preview(IReadOnlyList<string> blockers) => new(Report(), blockers, null);

    internal static ZReport Report() => new(
        Guid.CreateVersion7(), "Manhattan", Day, 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "America/New_York", "USD", DateTimeOffset.UtcNow,
        new ZSales(3, 33.94m, 0, 33.94m, 19.94m, 14.00m, 1.77m, 35.71m),
        new ZPayments([new ZMethod("Card", 2, 15.18m, 1.83m, 17.01m), new ZMethod("Cash", 1, 20.50m, 0.20m, 20.70m)], 17.01m, 20.50m, 0.03m),
        new ZTips(1.83m, 0.20m, 2.03m, [new ZStaffTips(Guid.CreateVersion7(), "Sam Lee", 1.83m, 0.20m, 3, 2.03m)]),
        new ZRefunds(2, 11.53m, 0.94m, 0, 11.53m, [new ZMethod("Card", 1, 5.00m, 0, 5.00m), new ZMethod("Cash", 1, 6.53m, 0, 6.53m)], 0),
        new ZCancellations(1, 1),
        new ZDrawers([new ZDrawer(Guid.CreateVersion7(), Guid.CreateVersion7(), DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, 100m, 20.70m, 6.53m, 0, 5m, 0, 109.17m, 109.00m, -0.17m)], 109.17m, 109.00m, -0.17m),
        new ZPsp(true, null, 17.01m, 17.01m, 0, []),
        0.83m);
}

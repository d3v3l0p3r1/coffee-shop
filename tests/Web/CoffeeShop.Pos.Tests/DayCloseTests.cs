using System.Net;
using Bunit;
using CoffeeShop.Pos.Pages;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

/// <summary>The POS day close (T27): a manager sees today's X report and closes the day; a cashier is sent to a manager.</summary>
public sealed class DayCloseTests : BunitContext
{
    private readonly FakeTimeProvider _clock = new();

    public DayCloseTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void A_manager_closes_the_day_and_sees_the_Z_report()
    {
        var (api, http, staff) = Api(_clock);
        staff.SignIn(new PinSessionResponse("token", _clock.GetUtcNow().AddHours(8), new Catalog.Contracts.StaffRosterEntryDto(Guid.CreateVersion7(), "Mia", "Manager")));
        Services.AddSingleton(api);
        Services.AddSingleton(staff);
        var report = Report();
        DayCloseInfo? closed = null;
        http.Respond = request => request.Method == HttpMethod.Post
            ? StubHandler.Json(closed = new DayCloseInfo(Guid.CreateVersion7(), report.BusinessDate, 1, "Closed", DateTimeOffset.UtcNow, null, null, null, null, report), HttpStatusCode.Created)
            : StubHandler.Json(new DayPreview(report, [], closed));

        var page = Render<DayClose>();
        page.WaitForElement("[data-test=day-close]");
        Assert.Equal("$0.83", page.Find("[data-test=z-net-tax]").TextContent);
        Assert.Equal("$17.01", page.Find("[data-test=z-card-total]").TextContent);
        page.Find("[data-test=day-close]").Click();

        page.WaitForAssertion(() => Assert.Contains("version 1", page.Find("[data-test=day-closed]").TextContent, StringComparison.Ordinal));
        Assert.Contains("\"businessDate\":\"2026-12-09\"", Assert.Single(http.Calls, c => c.Method == HttpMethod.Post).Body, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-test=day-close]"));
    }

    [Fact]
    public void A_cashier_is_asked_for_a_manager()
    {
        var (api, http, staff) = Api(_clock);
        staff.SignIn(new PinSessionResponse("token", _clock.GetUtcNow().AddHours(8), new Catalog.Contracts.StaffRosterEntryDto(Guid.CreateVersion7(), "Sam", "Cashier")));
        Services.AddSingleton(api);
        Services.AddSingleton(staff);

        var page = Render<DayClose>();

        Assert.NotNull(page.Find("[data-test=day-manager-only]"));
        Assert.Empty(http.Calls);
    }

    private static ZReport Report() => new(
        Guid.CreateVersion7(), "Manhattan", new DateOnly(2026, 12, 9), 1, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "America/New_York", "USD", DateTimeOffset.UtcNow,
        new ZSales(3, 33.94m, 0, 33.94m, 19.94m, 14.00m, 1.77m, 35.71m),
        new ZPayments([new ZMethod("Card", 2, 15.18m, 1.83m, 17.01m)], 17.01m, 20.50m, 0.03m),
        new ZTips(1.83m, 0.20m, 2.03m, []),
        new ZRefunds(2, 11.53m, 0.94m, 0, 11.53m, [], 0),
        new ZCancellations(1, 1),
        new ZDrawers([], 0, 0, 0),
        new ZPsp(true, null, 17.01m, 17.01m, 0, []),
        0.83m);
}

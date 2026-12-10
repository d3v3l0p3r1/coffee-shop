using System.Net;
using Bunit;
using CoffeeShop.Admin.Api;
using CoffeeShop.Admin.Auth;
using CoffeeShop.Admin.Forms;
using CoffeeShop.Admin.Pages;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor.Services;

namespace CoffeeShop.Admin.Tests;

/// <summary>The sales tax page (T28): the current NY quarter, figures and warnings, downloads, the owner's review note.</summary>
public sealed class SalesTaxTests : BunitContext
{
    private readonly FakeApi _api = new();
    private readonly List<SalesTaxSignoff> _signoffs = [];
    private readonly List<string> _queries = [];

    public SalesTaxTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddSingleton(_api.Client);
        _api.Respond = (request, _) => (request.Method.Method, request.RequestUri!.AbsolutePath) switch
        {
            ("GET", "/api/payments/reports/sales-tax") when request.RequestUri.Query.Contains("format=", StringComparison.Ordinal) =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("line,value\r\n") },
            ("GET", "/api/payments/reports/sales-tax") => FakeApi.Json(Report(request.RequestUri.Query)),
            ("GET", "/api/payments/reports/sales-tax/signoffs") => FakeApi.Json(_signoffs),
            ("POST", "/api/payments/reports/sales-tax/signoffs") => Signed(),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
    }

    [Fact]
    public void A_manager_sees_the_quarters_figures_and_warnings_and_downloads_the_CSV()
    {
        Services.AddSingleton<IAdminSession>(new FakeSession(AdminRoles.Manager));
        var page = Render<SalesTax>(p => p.Add(c => c.Today, new DateOnly(2026, 12, 10)));

        page.WaitForAssertion(() => Assert.Equal("$12.88", page.Find("[data-test=tax-net-due]").TextContent));
        Assert.Equal("?from=2026-12-01&to=2027-02-28", _queries[0]);
        Assert.Equal("$150.00", page.Find("[data-test=tax-taxable]").TextContent);
        Assert.Single(page.FindAll("[data-test=tax-exempt-category]"));
        Assert.Contains("not closed", page.Find("[data-test=tax-warning]").TextContent, StringComparison.Ordinal);
        Assert.Empty(page.FindAll("[data-test=tax-note]")); // owners record the review

        page.Find("[data-test=tax-csv]").Click();
        page.WaitForAssertion(() => Assert.Contains(JSInterop.Invocations, i => i.Identifier == "coffeeShopDownload" && (string)i.Arguments[0]! == "sales-tax-2026-12-01-2027-02-28.csv"));
    }

    [Fact]
    public void An_owner_records_the_accountants_review()
    {
        Services.AddSingleton<IAdminSession>(new FakeSession(AdminRoles.Owner));
        var page = Render<SalesTax>(p => p.Add(c => c.Today, new DateOnly(2026, 12, 10)));
        page.WaitForElement("[data-test=tax-note]");

        page.Find("input[data-test=tax-note]").Input("Reviewed by J. Smith, CPA");
        page.Find("[data-test=tax-signoff-save]").Click();

        page.WaitForAssertion(() => Assert.Contains("Reviewed by J. Smith, CPA", page.Find("[data-test=tax-signoff]").TextContent, StringComparison.Ordinal));
        Assert.Contains("\"note\":\"Reviewed by J. Smith, CPA\"", Assert.Single(_api.Calls, c => c.Method == HttpMethod.Post).Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026-12-10", "2026-12-01", "2027-02-28")]
    [InlineData("2027-01-15", "2026-12-01", "2027-02-28")]
    [InlineData("2026-03-01", "2026-03-01", "2026-05-31")]
    public void Quarters_follow_the_NY_periods(string today, string from, string to)
    {
        var quarters = SalesTaxPeriods.Recent(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), 2);

        Assert.Equal((DateOnly.Parse(from, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(to, System.Globalization.CultureInfo.InvariantCulture)), quarters[0]);
        Assert.Equal(quarters[0].From.AddDays(-1), quarters[1].To);
    }

    private HttpResponseMessage Signed()
    {
        var signoff = new SalesTaxSignoff(Guid.CreateVersion7(), new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), "Reviewed by J. Smith, CPA", 150m, 12.88m, null, DateTimeOffset.UtcNow);
        _signoffs.Add(signoff);
        return FakeApi.Json(signoff, HttpStatusCode.Created);
    }

    private SalesTaxReport Report(string query)
    {
        _queries.Add(query);
        return new SalesTaxReport(
            Guid.CreateVersion7(), "Manhattan", "NY-NYC", new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28), 90, 2, [new DateOnly(2026, 12, 2)],
            170m, 0, 170m, 150m, 20m, [new SalesTaxCategory("PackagedGroceryFood", 20m)], 13.32m, 0.44m, 4.40m, 12.88m,
            ["1 day(s) of the period are not closed and are not in the figures: 2026-12-02."],
            [new SalesTaxDay(new DateOnly(2026, 12, 1), 1, 120m, 0, 120m, 100m, 20m, 8.88m, 0, 8.88m)], DateTimeOffset.UtcNow);
    }
}

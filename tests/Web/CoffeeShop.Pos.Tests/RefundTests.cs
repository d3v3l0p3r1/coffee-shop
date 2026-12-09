using System.Net;
using Bunit;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Orders;
using CoffeeShop.Pos.Pages;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

/// <summary>The refund screen (T25): the estimate on the T18 example, what is left after a refund, and the request sent.</summary>
public sealed class RefundTests : BunitContext
{
    private static readonly OrderLineResponse LatteLine = new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "Latte", "M", 1, 6.00m, [], 0m, 6.00m, TaxCategory.PreparedFoodAndDrink, true, null, Station.Bar, null);

    private static readonly OrderLineResponse BagelLine = new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "Bagel", "R", 2, 7.00m, [], 0m, 14.00m, TaxCategory.PackagedGroceryFood, false, null, Station.Food, null);

    private static readonly OrderResponse Order = new(
        Guid.CreateVersion7(), 42, new DateOnly(2026, 12, 9), ConsumptionMode.ToGo, OrderStatus.Completed, null, [LatteLine, BagelLine],
        20.00m, 0m, 0.53m, 20.53m, "USD", 20.53m, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, null, null);

    private static readonly PaymentInfo CardPayment = new(
        Guid.CreateVersion7(), Order.Id, PaymentMethod.Card, PaymentStatus.Succeeded, 20.53m, 20.53m, 2.00m, "USD", "visa", "4242", null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);

    private readonly FakeTimeProvider _clock = new();

    public RefundTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void The_estimate_refunds_tax_only_on_taxable_items_and_the_tip_when_ticked()
    {
        var form = new RefundForm(Order, CardPayment, []) { WholeOrder = false };

        form.Pick(BagelLine, 1);
        Assert.Equal(7.00m, form.Estimate);
        form.Pick(LatteLine, 1);
        Assert.Equal(13.53m, form.Estimate);
        form.Pick(LatteLine, 1); // only one latte
        Assert.Equal(1, form.Picked(LatteLine.LineId));
        form.RefundTip = true;
        Assert.Equal(15.53m, form.Estimate);

        form.WholeOrder = true;
        Assert.Equal(22.53m, form.Estimate);
        Assert.False(form.CanSubmit); // no reason yet
        form.Reason = " Wrong order ";
        var request = form.ToRequest();
        Assert.Equal((null, true, "Wrong order", (PaymentMethod?)null), (request.Lines, request.RefundTip, request.Reason, request.Method));
    }

    [Fact]
    public void Refunded_units_and_amounts_are_no_longer_offered()
    {
        RefundInfo latteBack = new(
            Guid.CreateVersion7(), Order.Id, CardPayment.Id, PaymentMethod.Card, RefundStatus.Succeeded, 6.53m, 0.53m, 0m, 6.53m,
            [new RefundLine(LatteLine.LineId, 1)], "Cold", false, null, null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        RefundInfo failed = latteBack with { Id = Guid.CreateVersion7(), Status = RefundStatus.Failed, Lines = [new RefundLine(BagelLine.LineId, 2)], Amount = 14m };

        var form = new RefundForm(Order, CardPayment, [latteBack, failed]);

        Assert.Equal((14.00m, 2.00m), (form.AmountLeft, form.TipLeft));
        Assert.Equal((0, 2), (form.Left(LatteLine), form.Left(BagelLine)));
    }

    [Fact]
    public async Task A_manager_refunds_some_items_and_sees_the_outcome()
    {
        var (api, http, staff) = Api(_clock);
        staff.SignIn(new PinSessionResponse("token", _clock.GetUtcNow().AddHours(8), new Catalog.Contracts.StaffRosterEntryDto(Guid.CreateVersion7(), "Mia", "Manager")));
        Services.AddSingleton(api);
        Services.AddSingleton(staff);
        RefundInfo? issued = null;
        http.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            var p when p.EndsWith($"/orders/{Order.Id}", StringComparison.Ordinal) => StubHandler.Json(Order),
            "/api/payments/payments" => StubHandler.Json(new[] { CardPayment }),
            "/api/payments/refunds" when request.Method == HttpMethod.Get => StubHandler.Json(issued is null ? Array.Empty<RefundInfo>() : [issued]),
            "/api/payments/refunds" => StubHandler.Json(issued = new RefundInfo(
                Guid.CreateVersion7(), Order.Id, CardPayment.Id, PaymentMethod.Card, RefundStatus.Pending, 14.00m, 0m, 0m, 14.00m,
                [new RefundLine(BagelLine.LineId, 2)], "Stale", false, null, null, null, null, DateTimeOffset.UtcNow, null), HttpStatusCode.Created),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };

        var page = Render<Refund>(p => p.Add(c => c.OrderId, Order.Id));
        page.WaitForElement("[data-test=refund-submit]");
        page.Find("[data-test=refund-scope] .mud-toggle-item:nth-child(2)").Click();
        page.FindAll("[data-test='refund-line-Bagel'] [data-test=refund-plus]")[0].Click();
        page.FindAll("[data-test='refund-line-Bagel'] [data-test=refund-plus]")[0].Click();
        page.Find("input[data-test=refund-reason]").Input("Stale");
        Assert.Contains("14.00", page.Find("[data-test=refund-submit]").TextContent, StringComparison.Ordinal);
        await page.Find("[data-test=refund-submit]").ClickAsync(new());

        page.WaitForAssertion(() => Assert.Contains("sent back to the card", page.Find("[data-test=refund-result]").TextContent, StringComparison.Ordinal));
        var post = Assert.Single(http.Calls, c => c.Method == HttpMethod.Post);
        Assert.Contains($"\"lineId\":\"{BagelLine.LineId}\",\"quantity\":2", post.Body, StringComparison.Ordinal);
        Assert.Contains("\"lines\"", post.Body, StringComparison.Ordinal);
        Assert.Equal(0, page.FindAll("[data-test='refund-line-Bagel'] [data-test=refund-plus]").Count(b => !b.HasAttribute("disabled")));
    }

    [Fact]
    public void A_cashier_is_asked_for_a_manager()
    {
        var (api, http, staff) = Api(_clock);
        staff.SignIn(new PinSessionResponse("token", _clock.GetUtcNow().AddHours(8), new Catalog.Contracts.StaffRosterEntryDto(Guid.CreateVersion7(), "Sam", "Cashier")));
        Services.AddSingleton(api);
        Services.AddSingleton(staff);
        http.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/api/payments/payments" => StubHandler.Json(new[] { CardPayment }),
            "/api/payments/refunds" => StubHandler.Json(Array.Empty<RefundInfo>()),
            _ => StubHandler.Json(Order),
        };

        var page = Render<Refund>(p => p.Add(c => c.OrderId, Order.Id));

        page.WaitForElement("[data-test=refund-manager-only]");
        Assert.Empty(page.FindAll("[data-test=refund-submit]"));
    }
}

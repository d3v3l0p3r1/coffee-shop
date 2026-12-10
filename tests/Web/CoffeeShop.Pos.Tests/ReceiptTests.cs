using System.Net;
using Bunit;
using CoffeeShop.Pos.Components;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

/// <summary>Receipts on the POS (T26): the printed layout from the Payments document, print and email delivery.</summary>
public sealed class ReceiptTests : BunitContext
{
    private static readonly Guid OrderId = Guid.CreateVersion7();

    private static readonly ReceiptDocument CashSale = new(
        "Sale", "MAN1-2026-000042", null, new ReceiptStore("Coffee Shop Manhattan", "12 Main St, New York, NY 10001", "+1 212 555 0100", null),
        DateTimeOffset.UtcNow, "2026-12-09 09:15", 42, "Mia", "TO GO",
        [
            new ReceiptLine(1, "Latte", "M", [new ReceiptModifier("Oat milk", 1, 0.75m)], 6.00m, true),
            new ReceiptLine(2, "Bagel", "R", [], 14.00m, false),
        ],
        20.00m, 0m, 6.00m, "NY sales tax 8.875%", 0.53m, 20.53m,
        new ReceiptPayment("Cash", null, null, null, -0.03m, 20.70m, 25.00m, 4.30m), 0.20m, null, "Thank you!", "USD");

    private readonly FakeTimeProvider _clock = new();
    private readonly StubHandler _http;

    public ReceiptTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var (api, http, _) = Api(_clock);
        _http = http;
        Services.AddSingleton(api);
    }

    [Fact]
    public void The_receipt_shows_taxable_marks_the_tax_line_rounding_tip_and_change()
    {
        var view = Render<ReceiptView>(p => p.Add(c => c.Document, CashSale));

        var lines = view.FindAll("[data-test=receipt-line]");
        Assert.Equal(2, lines.Count);
        Assert.EndsWith("$6.00 T", lines[0].TextContent.Trim(), StringComparison.Ordinal);
        Assert.DoesNotContain(" T", lines[1].TextContent.Trim()[^3..], StringComparison.Ordinal);
        Assert.Contains("NY sales tax 8.875%", view.Find("[data-test=receipt-tax]").TextContent, StringComparison.Ordinal);
        Assert.Contains("$20.53", view.Find("[data-test=receipt-total]").TextContent, StringComparison.Ordinal);
        Assert.Contains("-$0.03", view.Find("[data-test=receipt-rounding]").TextContent, StringComparison.Ordinal);
        Assert.Contains("$0.20", view.Find("[data-test=receipt-tip]").TextContent, StringComparison.Ordinal);
        Assert.Contains("MAN1-2026-000042", view.Markup, StringComparison.Ordinal);
        Assert.Contains("Cashier: Mia", view.Markup, StringComparison.Ordinal);
        Assert.Contains("Change", view.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refund_receipt_names_the_original_and_the_reason()
    {
        var refund = CashSale with
        {
            Kind = "Refund",
            ReceiptNumber = "MAN1-2026-000043",
            OriginalReceiptNumber = "MAN1-2026-000042",
            Refund = new ReceiptRefund(14.00m, 0m, 0m, 14.00m, "Stale"),
            Payment = CashSale.Payment with { CashRounding = 0, Tendered = null, Change = null },
        };

        var view = Render<ReceiptView>(p => p.Add(c => c.Document, refund));

        Assert.Contains("REFUND", view.Markup, StringComparison.Ordinal);
        Assert.Contains("Original receipt MAN1-2026-000042", view.Markup, StringComparison.Ordinal);
        Assert.Contains("Total refunded", view.Find("[data-test=receipt-total]").TextContent, StringComparison.Ordinal);
        Assert.Contains("Reason: Stale", view.Markup, StringComparison.Ordinal);
    }

    [Fact]
    public void Print_marks_the_receipt_printed_and_opens_the_print_dialog()
    {
        _http.Respond = _ => StubHandler.Json(Info(ReceiptDelivery.Print));

        var actions = Render<ReceiptActions>(p => p.Add(c => c.OrderId, OrderId));
        actions.Find("[data-test=receipt-print]").Click();

        actions.WaitForAssertion(() => Assert.Contains("sent to the printer", actions.Find("[data-test=receipt-message]").TextContent, StringComparison.Ordinal));
        var call = Assert.Single(_http.Calls);
        Assert.Equal($"/api/payments/receipts/{OrderId}/deliver", call.Path);
        Assert.Contains("\"via\":\"Print\"", call.Body, StringComparison.Ordinal);
        Assert.NotEmpty(actions.FindAll(".receipt-print [data-test=receipt-view]"));
        Assert.Contains(JSInterop.Invocations, i => i.Identifier == "print");
    }

    [Fact]
    public void Email_sends_the_address_once_and_clears_it()
    {
        _http.Respond = _ => StubHandler.Json(Info(ReceiptDelivery.Email));

        var actions = Render<ReceiptActions>(p => p.Add(c => c.OrderId, OrderId));
        actions.Find("[data-test=receipt-email]").Click();
        actions.Find("input[data-test=receipt-email-address]").Input("guest@example.com");
        actions.Find("[data-test=receipt-email-send]").Click();

        actions.WaitForAssertion(() => Assert.Contains("emailed", actions.Find("[data-test=receipt-message]").TextContent, StringComparison.Ordinal));
        var call = Assert.Single(_http.Calls);
        Assert.Contains("\"via\":\"Email\"", call.Body, StringComparison.Ordinal);
        Assert.Contains("guest@example.com", call.Body, StringComparison.Ordinal);
        Assert.Empty(actions.FindAll("[data-test=receipt-email-address]"));
    }

    [Fact]
    public void A_receipt_not_issued_yet_asks_to_try_again()
    {
        _http.Respond = _ => StubHandler.Problem(HttpStatusCode.NotFound, "No receipt.");

        var actions = Render<ReceiptActions>(p => p.Add(c => c.OrderId, OrderId));
        actions.Find("[data-test=receipt-print]").Click();

        actions.WaitForAssertion(() => Assert.Contains("not ready yet", actions.Find("[data-test=receipt-message]").TextContent, StringComparison.Ordinal));
        Assert.DoesNotContain(JSInterop.Invocations, i => i.Identifier == "print");
    }

    private static ReceiptInfo Info(ReceiptDelivery via) =>
        new(Guid.CreateVersion7(), OrderId, null, CashSale.ReceiptNumber, "Sale", CashSale, null, via, DateTimeOffset.UtcNow);
}

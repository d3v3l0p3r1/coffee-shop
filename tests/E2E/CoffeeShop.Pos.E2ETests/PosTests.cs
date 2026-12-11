using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.Testing;
using CoffeeShop.DevSeed;
using Microsoft.Playwright;

namespace CoffeeShop.Pos.E2ETests;

/// <summary>
/// The counter POS in a browser against the real local system (T20 acceptance 6): PIN, the for here / to go step,
/// an item with modifiers, the server's quote, creating and paying the order (card on the fake reader), the ticket on
/// the barista display within 2 s, and status updates pushed to the orders list. Cash (T24): rounded down to the
/// nickel, the drawer opened from the tender screen, the change, and the drawer's expected cash. Refunds (T25, T33): a
/// cashier cannot refund; a manager signing in on the register with their PIN refunds the card.
/// </summary>
[Trait("Category", "E2E")]
public sealed class PosTests(PosApp pos)
{
    private static readonly string[] KdsRole = ["KdsDevice"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cashier_takes_a_two_drink_order_with_modifiers_and_it_reaches_the_barista_display()
    {
        var page = await pos.NewTabletAsync();
        await SignInAsync(page, "Alex", "1234");

        // For here / to go comes first: no menu before it.
        await Expect(page.Locator("[data-test=mode-to-go]")).ToBeVisibleAsync();
        Assert.Equal(0, await page.Locator("[data-test^=item-]").CountAsync());
        var entry = Stopwatch.StartNew();
        await page.ClickAsync("[data-test=mode-to-go]");

        await page.ClickAsync("[data-test='item-Latte']");
        await Expect(page.Locator("[data-test=modifier-add]")).ToBeEnabledAsync(); // milk is optional on the demo latte
        await page.ClickAsync("[data-test='size-M']");
        await page.ClickAsync("[data-test='option-Oat milk']");
        await page.ClickAsync("[data-test='option-Extra shot']");
        await Expect(page.Locator("[data-test=allergens]")).ToContainTextAsync("gluten");
        await page.ClickAsync("[data-test=modifier-add]");
        await page.ClickAsync("[data-test='item-Americano']");
        await page.ClickAsync("[data-test='size-S']");
        await page.ClickAsync("[data-test=modifier-add]");

        // Totals are the server's: (5.25 + 0.75 + 0.90) + 3.50 = 10.40, NYC tax 8.875 % = 0.92.
        await Expect(page.Locator("[data-test=total]")).ToHaveTextAsync("11.32");
        await Expect(page.Locator("[data-test=tax]")).ToHaveTextAsync("0.92");
        await page.ClickAsync("[data-test=pay-card]");
        await Expect(page.Locator("[data-test=paid]")).ToContainTextAsync("paid");
        TestContext.Current.SendDiagnosticMessage($"order entered and paid in {entry.Elapsed.TotalSeconds:F1} s");
        var paidAt = Stopwatch.StartNew();
        var number = int.Parse((await page.TextContentAsync("[data-test=paid]"))!.Split('#', ' ')[2], System.Globalization.CultureInfo.InvariantCulture);

        // Phase 2 exit: the order is on the KDS (its API; the KDS screen is T21) within 2 s.
        using var kds = await KdsAsync();
        JsonElement ticket = default;
        while (paidAt.Elapsed < TimeSpan.FromSeconds(10))
        {
            var tickets = await kds.GetFromJsonAsync<JsonElement>("/api/barista/tickets", Ct);
            if (tickets.EnumerateArray().FirstOrDefault(t => t.GetProperty("orderNumber").GetInt32() == number) is { ValueKind: JsonValueKind.Object } found)
            {
                ticket = found;
                break;
            }

            await Task.Delay(100, Ct);
        }

        Assert.True(paidAt.Elapsed < TimeSpan.FromSeconds(2), $"ticket after {paidAt.Elapsed.TotalMilliseconds:F0} ms");
        Assert.Equal(["Latte", "Americano"], ticket.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("name").GetString()));

        // The barista starts and finishes it; the POS orders list follows over the hub.
        await page.ClickAsync("[data-test=receipt-none]");
        await page.ClickAsync("[data-test=nav-orders]");
        var row = page.Locator($"[data-test='order-{number}']");
        await Expect(row.Locator("[data-test=order-status]")).ToHaveTextAsync("Paid");
        var ticketId = ticket.GetProperty("id").GetGuid();
        (await kds.PostAsync(new Uri($"/api/barista/tickets/{ticketId}/start", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        await Expect(row.Locator("[data-test=order-status]")).ToHaveTextAsync("InProgress");
        (await kds.PostAsync(new Uri($"/api/barista/tickets/{ticketId}/ready", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        await Expect(row.Locator("[data-test=order-status]")).ToHaveTextAsync("Completed");
    }

    [Fact]
    public async Task A_cash_sale_is_rounded_down_shows_the_change_and_lands_in_the_drawer()
    {
        var page = await pos.NewTabletAsync();
        await SignInAsync(page, "Alex", "1234");
        await page.ClickAsync("[data-test=mode-to-go]");
        await page.ClickAsync("[data-test='item-Americano']");
        await page.ClickAsync("[data-test='size-S']");
        await page.ClickAsync("[data-test=modifier-add]");

        // 3.50 + 0.31 tax = 3.81; cash is rounded down to 3.80.
        await Expect(page.Locator("[data-test=total]")).ToHaveTextAsync("3.81");
        await page.ClickAsync("[data-test=pay-cash]");
        await Expect(page.Locator("[data-test=cash-tender]")).ToBeVisibleAsync();
        await Expect(page.Locator("[data-test=drawer-closed]")).ToBeVisibleAsync(); // a new register: no drawer yet
        await page.ClickAsync("[data-test=open-drawer]"); // with the $100 float

        await Expect(page.Locator("[data-test=cash-due]")).ToHaveTextAsync("3.80");
        await Expect(page.Locator("[data-test=cash-rounding]")).ToHaveTextAsync("-0.01");
        await page.ClickAsync("[data-test=tender-5]");
        await Expect(page.Locator("[data-test=change-due]")).ToHaveTextAsync("1.20");
        await page.ClickAsync("[data-test=cash-confirm]");
        await Expect(page.Locator("[data-test=paid-change]")).ToHaveTextAsync("Change 1.20");

        await page.ClickAsync("[data-test=receipt-none]");
        await page.ClickAsync("[data-test=nav-drawer]");
        await Expect(page.Locator("[data-test=drawer-expected]")).ToHaveTextAsync("103.80");
    }

    [Fact]
    public async Task A_cashier_cannot_refund_and_a_manager_signing_in_with_a_pin_refunds_the_card()
    {
        var page = await pos.NewTabletAsync();
        await SignInAsync(page, "Alex", "1234");
        await page.ClickAsync("[data-test=mode-to-go]");
        await page.ClickAsync("[data-test='item-Americano']");
        await page.ClickAsync("[data-test='size-S']");
        await page.ClickAsync("[data-test=modifier-add]");
        await Expect(page.Locator("[data-test=total]")).ToHaveTextAsync("3.81");
        await page.ClickAsync("[data-test=pay-card]");
        await Expect(page.Locator("[data-test=paid]")).ToContainTextAsync("paid");
        var number = int.Parse((await page.TextContentAsync("[data-test=paid]"))!.Split('#', ' ')[2], System.Globalization.CultureInfo.InvariantCulture);
        await page.ClickAsync("[data-test=receipt-none]");

        // A cashier sees no Refund button, and the refund screen asks for a manager.
        await page.ClickAsync("[data-test=nav-orders]");
        var row = page.Locator($"[data-test='order-{number}']");
        await Expect(row.Locator("[data-test=order-status]")).ToHaveTextAsync("Paid");
        await Expect(row.Locator("[data-test=order-refund]")).ToHaveCountAsync(0);

        // The manager signs in on the same register with their PIN and refunds the whole order to the card.
        await page.ClickAsync("[data-test=lock]");
        await SignInAsync(page, "Morgan", PosDemo.Staff.Single(s => s.Name == "Morgan").Pin);
        await page.ClickAsync("[data-test=nav-orders]");
        await row.Locator("[data-test=order-refund]").ClickAsync();
        await Expect(page.Locator("[data-test=refund-page]")).ToContainTextAsync($"#{number}");
        await page.Locator("input[data-test=refund-reason], [data-test=refund-reason] input").First.FillAsync("Customer changed their mind");
        await Expect(page.Locator("[data-test=refund-submit]")).ToContainTextAsync("3.81");
        await page.ClickAsync("[data-test=refund-submit]");
        await Expect(page.Locator("[data-test=refund-result]")).ToContainTextAsync("3.81");
    }

    [Fact]
    public async Task A_wrong_pin_is_refused_and_lock_returns_to_the_pin_screen()
    {
        var page = await pos.NewTabletAsync();
        await page.ClickAsync("[data-test='staff-Sam']");
        foreach (var digit in "0000")
        {
            await page.ClickAsync($"[data-test=pin-{digit}]");
        }

        await page.ClickAsync("[data-test=pin-ok]");
        await Expect(page.Locator("[data-test=pin-error]")).ToBeVisibleAsync();

        await SignInAsync(page, "Sam", PosDemo.Staff.Single(s => s.Name == "Sam").Pin);
        await Expect(page.Locator("[data-test=staff-name]")).ToHaveTextAsync("Sam");
        await page.ClickAsync("[data-test=lock]");
        await Expect(page.Locator("[data-test='staff-Sam']")).ToBeVisibleAsync();
    }

    private static async Task SignInAsync(IPage page, string name, string pin)
    {
        await page.ClickAsync($"[data-test='staff-{name}']");
        foreach (var digit in pin)
        {
            await page.ClickAsync($"[data-test=pin-{digit}]");
        }

        await page.ClickAsync("[data-test=pin-ok]");
        await Expect(page.Locator("[data-test=staff-name]")).ToHaveTextAsync(name);
    }

    private async Task<HttpClient> KdsAsync()
    {
        var client = pos.App.CreateHttpClient("host");
        using var token = await client.PostAsJsonAsync("/dev/token", new { roles = KdsRole, storeId = PosDemo.ManhattanStoreId }, Ct);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString());
        return client;
    }

    private static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);
}

using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using CoffeeShop.DevSeed;
using Microsoft.Playwright;

namespace CoffeeShop.Pos.E2ETests;

/// <summary>
/// The back office in a browser against the real local system (T22 acceptance): a manager creates an item with a size,
/// a modifier group, an allergen and a picture, then changes its price, and an open counter POS shows each change
/// within 2 s without a reload.
/// </summary>
[Trait("Category", "E2E")]
public sealed class AdminTests(PosApp pos)
{
    private static readonly TimeSpan OnPos = TimeSpan.FromSeconds(2);

    // A 1x1 transparent PNG: enough for the upload and the preview.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    [Fact]
    public async Task A_new_item_and_a_price_change_reach_an_open_pos_within_2_seconds()
    {
        // The counter is open on the menu.
        var till = await pos.NewTabletAsync();
        await till.ClickAsync("[data-test='staff-Alex']");
        foreach (var digit in PosDemo.Staff.Single(s => s.Name == "Alex").Pin)
        {
            await till.ClickAsync($"[data-test=pin-{digit}]");
        }

        await till.ClickAsync("[data-test=pin-ok]");
        await till.ClickAsync("[data-test=mode-to-go]");
        await Expect(till.Locator("[data-test='item-Latte']")).ToBeVisibleAsync();

        // A manager adds a drink in the first category (the editor's default).
        var name = "Mocha " + Guid.NewGuid().ToString("N")[..6];
        var admin = await pos.NewAdminAsync();
        await admin.ClickAsync("[data-test=sign-in-Manager]");
        await admin.ClickAsync("[data-test=nav-items]");
        await admin.ClickAsync("[data-test=new-item]");
        await admin.FillAsync("[data-test=name]", name);
        await admin.FillAsync("[data-test=size-code]", "M");
        await admin.FillAsync("[data-test=size-name]", "Medium");
        await admin.FillAsync("[data-test=size-price]", "5.50");
        await admin.CheckAsync("[data-test='group-Milk']");
        await admin.CheckAsync("[data-test='allergen-milk']");
        await admin.SetInputFilesAsync("input[type=file]", new FilePayload { Name = "mocha.png", MimeType = "image/png", Buffer = Png });
        await Expect(admin.Locator("[data-test=image-preview]")).ToBeVisibleAsync();

        await admin.ClickAsync("[data-test=save]");
        await admin.WaitForURLAsync(new Regex(@"/menu/items/[0-9a-f-]{36}$"));
        await Expect(admin.Locator("[data-test=image-preview]")).ToHaveAttributeAsync("src", new Regex("^https?://"));
        var saved = Stopwatch.StartNew();
        var tile = till.Locator($"[data-test='item-{name}']");
        await Expect(tile).ToBeVisibleAsync(new() { Timeout = (float)OnPos.TotalMilliseconds });
        TestContext.Current.SendDiagnosticMessage($"new item on the POS {saved.ElapsedMilliseconds} ms after saving");
        await Expect(tile).ToContainTextAsync("5.50");

        // The POS offers the group the manager attached.
        await tile.ClickAsync();
        await Expect(till.Locator("[data-test='option-Oat milk']")).ToBeVisibleAsync();
        await till.Keyboard.PressAsync("Escape");

        // A price change follows the same way.
        await admin.FillAsync("[data-test=size-price]", "6.25");
        var response = await admin.RunAndWaitForResponseAsync(
            () => admin.ClickAsync("[data-test=save]"),
            r => r.Request.Method == "PUT" && r.Url.Contains("/api/catalog/admin/items/", StringComparison.Ordinal));
        Assert.True(response.Ok, $"update returned {response.Status}");
        var changed = Stopwatch.StartNew();
        await Expect(tile).ToContainTextAsync(6.25m.ToString("0.00", CultureInfo.InvariantCulture), new() { Timeout = (float)OnPos.TotalMilliseconds });
        TestContext.Current.SendDiagnosticMessage($"new price on the POS {changed.ElapsedMilliseconds} ms after saving");
    }

    private static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);
}

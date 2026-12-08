using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting.Testing;
using CoffeeShop.DevSeed;
using Microsoft.Playwright;

namespace CoffeeShop.Pos.E2ETests;

/// <summary>
/// The barista display in a browser against the real local system (T21): a paid order appears with a chime, taps reach
/// every display of the store, recall, a cancel shows struck through with its own tone and leaves after 30 s, and the
/// screen recovers from a 30 s network cut without a reload.
/// </summary>
[Trait("Category", "E2E")]
public sealed class KdsTests(PosApp pos)
{
    private static readonly string[] ManagerRole = ["Manager"];
    private static readonly string[] KdsRole = ["KdsDevice"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_paid_order_appears_with_a_chime_and_taps_reach_every_display_within_a_second()
    {
        var display = await pos.NewDisplayAsync();
        var other = await pos.NewDisplayAsync();
        await OnlineAsync(display);
        await OnlineAsync(other);
        await display.ClickAsync("[data-test=ticket-count]"); // the first touch allows sound
        await Expect(display.Locator("[data-test=sound-blocked]")).ToBeHiddenAsync();

        using var api = pos.App.CreateHttpClient("host");
        var (_, number) = await PosDemo.PlaceOrderAsync(api, "Zoe", toGo: true, note: "Extra hot", ct: Ct);
        var paid = Stopwatch.StartNew();

        var card = display.Locator($"[data-test=ticket-{number}]");
        await Expect(card).ToBeVisibleAsync(new() { Timeout = 2_000 });
        TestContext.Current.SendDiagnosticMessage($"ticket on the display {paid.ElapsedMilliseconds} ms after payment");
        Assert.Equal("New", await card.GetAttributeAsync("data-status"));
        await Expect(card.Locator("[data-test=ticket-label]")).ToHaveTextAsync("Zoe");
        await Expect(card.Locator("[data-test=ticket-mode]")).ToHaveTextAsync("TO GO");
        await Expect(card.Locator("[data-test=ticket-note]")).ToHaveTextAsync("Extra hot");
        await Expect(card.Locator("[data-test=ticket-line]")).ToHaveCountAsync(3);
        Assert.Contains("sine", await TonesAsync(display));

        // Tap = start, tap again = ready; the other display follows within a second.
        var mirrored = other.Locator($"[data-test=ticket-{number}]");
        await card.ClickAsync();
        await Expect(mirrored).ToHaveAttributeAsync("data-status", "InProgress", new() { Timeout = 1_000 });
        await Expect(display.Locator($"[data-test=column-InProgress] [data-test=ticket-{number}]")).ToBeVisibleAsync();
        await card.ClickAsync();
        await Expect(mirrored).ToHaveAttributeAsync("data-status", "Ready", new() { Timeout = 1_000 });
        await Expect(other.Locator($"[data-test=column-Ready] [data-test=ticket-{number}]")).ToBeVisibleAsync();

        // Recall lists what was made; recalling puts it back in Ready.
        await display.ClickAsync("[data-test=recall]");
        await display.ClickAsync($"[data-test=recall-{number}]");
        await Expect(display.GetByText($"#{number} is back in Ready")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task A_cancelled_ticket_is_struck_through_with_its_own_tone_and_leaves_after_30_seconds()
    {
        var display = await pos.NewDisplayAsync();
        await OnlineAsync(display);
        await display.ClickAsync("[data-test=ticket-count]");
        using var api = pos.App.CreateHttpClient("host");
        var (orderId, number) = await PosDemo.PlaceOrderAsync(api, "Yan", ct: Ct);
        var card = display.Locator($"[data-test=ticket-{number}]");
        await Expect(card).ToBeVisibleAsync();

        // A manager cancels the paid order (refund approval is theirs).
        using var manager = await TokenAsync(api, ManagerRole);
        using var cancel = await manager.PostAsJsonAsync($"/api/ordering/orders/{orderId}/cancel", new { reason = "CancelledByStaff" }, Ct);
        cancel.EnsureSuccessStatusCode();

        await Expect(card).ToHaveAttributeAsync("data-status", "Cancelled", new() { Timeout = 5_000 });
        await Expect(card.Locator("[data-test=ticket-cancelled]")).ToBeVisibleAsync();
        Assert.Contains("square", await TonesAsync(display));
        await card.ClickAsync(); // a cancelled ticket has no next step
        Assert.Equal("Cancelled", await card.GetAttributeAsync("data-status"));
        await Expect(card).ToBeHiddenAsync(new() { Timeout = 40_000 });
    }

    [Fact]
    public async Task After_a_30_second_network_cut_the_display_recovers_the_right_tickets_without_a_reload()
    {
        // Browser offline mode stops new requests but leaves an open WebSocket alone; the route lets the test cut it too.
        var sockets = new List<IWebSocketRoute>();
        var display = await pos.NewDisplayAsync(context => context.RouteWebSocketAsync("**/hubs/kds**", socket =>
        {
            socket.ConnectToServer();
            sockets.Add(socket);
        }));
        await OnlineAsync(display);
        using var api = pos.App.CreateHttpClient("host");
        var (_, before) = await PosDemo.PlaceOrderAsync(api, "Xia", ct: Ct);
        await Expect(display.Locator($"[data-test=ticket-{before}]")).ToBeVisibleAsync();

        await display.Context.SetOfflineAsync(true);
        var cut = Stopwatch.StartNew();
        foreach (var socket in sockets)
        {
            await socket.CloseAsync(new() { Code = 1001, Reason = "network cut" });
        }

        await Expect(display.Locator("[data-test=connection]")).ToHaveAttributeAsync("data-state", "Offline", new() { Timeout = 20_000 });

        // Meanwhile another display starts the old ticket and a new order arrives.
        var (_, during) = await PosDemo.PlaceOrderAsync(api, "Wes", ct: Ct);
        using var kds = await TokenAsync(api, KdsRole);
        var tickets = await kds.GetFromJsonAsync<JsonElement>("/api/barista/tickets", Ct);
        var ticketId = tickets.EnumerateArray().Single(t => t.GetProperty("orderNumber").GetInt32() == before).GetProperty("id").GetGuid();
        (await kds.PostAsync(new Uri($"/api/barista/tickets/{ticketId}/start", UriKind.Relative), null, Ct)).EnsureSuccessStatusCode();
        await Task.Delay(TimeSpan.FromSeconds(30) - cut.Elapsed, Ct);
        await Expect(display.Locator($"[data-test=ticket-{during}]")).ToHaveCountAsync(0);

        await display.Context.SetOfflineAsync(false);
        await Expect(display.Locator("[data-test=connection]")).ToHaveAttributeAsync("data-state", "Online", new() { Timeout = 15_000 });
        await Expect(display.Locator($"[data-test=ticket-{during}]")).ToBeVisibleAsync(new() { Timeout = 5_000 });
        await Expect(display.Locator($"[data-test=ticket-{before}]")).ToHaveAttributeAsync("data-status", "InProgress");
    }

    /// <summary>The first load of the app (WebAssembly runtime, then the hub) can take a while on a busy machine.</summary>
    private static Task OnlineAsync(IPage page) =>
        Expect(page.Locator("[data-test=connection]")).ToHaveAttributeAsync("data-state", "Online", new() { Timeout = 30_000 });

    private static async Task<string[]> TonesAsync(IPage page) => await page.EvaluateAsync<string[]>("() => window.__tones");

    private static async Task<HttpClient> TokenAsync(HttpClient api, string[] roles)
    {
        using var token = await api.PostAsJsonAsync("/dev/token", new { roles, storeId = PosDemo.ManhattanStoreId }, Ct);
        token.EnsureSuccessStatusCode();
        var client = new HttpClient { BaseAddress = api.BaseAddress };
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", (await token.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString());
        return client;
    }

    private static ILocatorAssertions Expect(ILocator locator) => Assertions.Expect(locator);
}

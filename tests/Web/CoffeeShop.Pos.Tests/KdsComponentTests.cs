using System.Net;
using Bunit;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Components.Kds;
using CoffeeShop.Pos.Kds;
using CoffeeShop.Pos.Orders;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using static CoffeeShop.Pos.Tests.KdsData;

namespace CoffeeShop.Pos.Tests;

/// <summary>bUnit tests of the barista display (T21): the ticket card and its timer colours, and the page.</summary>
public sealed class KdsComponentTests : BunitContext
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero));
    private readonly FakeFeed _feed = new();
    private readonly FakeDevice _device = new();
    private readonly List<KdsTicket> _server = [];
    private readonly StubHandler _http;

    public KdsComponentTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
        var (api, http, staff) = TestData.Api(_clock);
        _http = http;
        _http.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/api/barista/tickets" => StubHandler.Json(_server.ToList()),
            var path when path.EndsWith("/start", StringComparison.Ordinal) => StubHandler.Json(Start(path)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        Services.AddSingleton(api);
        Services.AddSingleton(staff);
        Services.AddSingleton<TimeProvider>(_clock);
        Services.AddSingleton<IKdsFeed>(_feed);
        Services.AddSingleton<IKdsDevice>(_device);
        Services.AddSingleton<TicketBoard>();
        Services.AddSingleton<PosState>();
    }

    private DateTimeOffset Now => _clock.GetUtcNow();

    [Fact]
    public void A_card_shows_number_name_mode_lines_modifiers_and_the_note()
    {
        var ticket = Ticket(Now, stations: "Bar,Food", label: "Zoe", mode: ConsumptionMode.ToGo, note: "Warm it up");

        var card = Render<TicketCard>(p => p.Add(c => c.Ticket, ticket).Add(c => c.Age, TimeSpan.FromSeconds(65)));

        Assert.Equal($"#{ticket.OrderNumber}", card.Find("[data-test=ticket-number]").TextContent);
        Assert.Equal("Zoe", card.Find("[data-test=ticket-label]").TextContent);
        Assert.Equal("TO GO", card.Find("[data-test=ticket-mode]").TextContent.Trim());
        Assert.Equal("1:05", card.Find("[data-test=ticket-age]").TextContent);
        Assert.Equal(2, card.FindAll("[data-test=ticket-line]").Count);
        Assert.Equal(["Oat milk", "Extra shot"], card.FindAll(".kds-modifier").Select(m => m.TextContent));
        Assert.Equal("Warm it up", card.Find("[data-test=ticket-note]").TextContent);
        Assert.Empty(card.FindAll("[data-test=ticket-cancelled]"));
    }

    [Theory]
    [InlineData(AgeLevel.Normal, "kds-age-normal")]
    [InlineData(AgeLevel.Warning, "kds-age-warning")]
    [InlineData(AgeLevel.Late, "kds-age-late")]
    public void The_timer_takes_the_colour_of_its_level(AgeLevel level, string css)
    {
        var card = Render<TicketCard>(p => p.Add(c => c.Ticket, Ticket(Now)).Add(c => c.Level, level));

        Assert.Contains(css, card.Find("[data-test=ticket-age]").ClassList);
    }

    [Fact]
    public void A_cancelled_card_is_struck_through_and_ignores_taps()
    {
        var taps = 0;
        var card = Render<TicketCard>(p => p
            .Add(c => c.Ticket, Ticket(Now, TicketStatus.Cancelled))
            .Add(c => c.OnTap, _ => taps++));

        var root = card.Find(".kds-card");
        root.PointerDown();
        root.PointerUp();

        Assert.Contains("kds-status-cancelled", root.ClassList);
        Assert.NotNull(card.Find("[data-test=ticket-cancelled]"));
        Assert.Equal(0, taps);
    }

    [Fact]
    public void A_tap_acts_and_a_long_press_opens_recall_instead()
    {
        var (taps, holds) = (0, 0);
        var card = Render<TicketCard>(p => p
            .Add(c => c.Ticket, Ticket(Now))
            .Add(c => c.OnTap, _ => taps++)
            .Add(c => c.OnHold, () => holds++));

        card.Find(".kds-card").PointerDown();
        card.Find(".kds-card").PointerUp();
        Assert.Equal((1, 0), (taps, holds));

        card.Find(".kds-card").PointerDown();
        card.WaitForAssertion(() => Assert.Equal(1, holds), TimeSpan.FromSeconds(3));
        card.Find(".kds-card").PointerUp();
        Assert.Equal(1, taps);
    }

    [Fact]
    public void The_page_restores_the_station_filter_chimes_on_new_tickets_and_a_tap_starts_one()
    {
        _device.Settings["kds.station"] = "Food";
        var latte = Ticket(Now.AddMinutes(-4));
        var croissant = Ticket(Now.AddMinutes(-1), stations: "Food");
        _server.AddRange([latte, croissant]);

        var page = Render<Pages.Kds>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"[data-test=ticket-{croissant.OrderNumber}]")));

        Assert.Empty(page.FindAll($"[data-test=ticket-{latte.OrderNumber}]"));
        page.Find("[data-test=station-All]").Click();
        Assert.Equal("All", _device.Settings["kds.station"]);
        Assert.Equal("Warning", page.Find($"[data-test=ticket-{latte.OrderNumber}]").GetAttribute("data-age"));

        var fresh = Ticket(Now);
        _feed.Send(KdsHubClient.TicketCreated, fresh);
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"[data-test=ticket-{fresh.OrderNumber}]")));
        Assert.Equal([KdsSound.NewTicket], _device.Played);

        _server.Add(fresh);
        page.Find($"[data-test=ticket-{fresh.OrderNumber}]").PointerDown();
        page.Find($"[data-test=ticket-{fresh.OrderNumber}]").PointerUp();
        page.WaitForAssertion(() => Assert.NotNull(page.Find($"[data-test=column-InProgress] [data-test=ticket-{fresh.OrderNumber}]")));
    }

    [Fact]
    public void A_muted_display_stays_silent()
    {
        _device.Settings["kds.muted"] = "true";
        var page = Render<Pages.Kds>();
        page.WaitForAssertion(() => Assert.NotNull(page.Find("[data-test=muted]")));

        _feed.Send(KdsHubClient.TicketCreated, Ticket(Now));

        page.WaitForAssertion(() => Assert.Single(page.FindAll("[data-test^=ticket-1]")));
        Assert.Empty(_device.Played);
    }

    [Fact]
    public void The_connection_dot_goes_amber_then_red()
    {
        var page = Render<Pages.Kds>();
        _feed.Set(FeedState.Connected);
        page.WaitForAssertion(() => Assert.Equal("Online", page.Find("[data-test=connection]").GetAttribute("data-state")));

        _feed.Set(FeedState.Reconnecting);
        page.WaitForAssertion(() => Assert.Equal("Reconnecting", page.Find("[data-test=connection]").GetAttribute("data-state")));
        _clock.Advance(TimeSpan.FromSeconds(11));
        page.WaitForAssertion(() => Assert.Equal("Offline", page.Find("[data-test=connection]").GetAttribute("data-state")));
        Assert.Contains("Offline", page.Find("[data-test=connection-text]").TextContent, StringComparison.Ordinal);
    }

    private KdsTicket Start(string path)
    {
        var id = Guid.Parse(path.Split('/')[^2]);
        var index = _server.FindIndex(t => t.Id == id);
        _server[index] = _server[index] with { Status = TicketStatus.InProgress, StartedAt = Now };
        return _server[index];
    }
}

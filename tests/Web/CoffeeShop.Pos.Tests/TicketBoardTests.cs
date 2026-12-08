using System.Net;
using CoffeeShop.Pos.Kds;
using CoffeeShop.Web.Shared;
using Microsoft.Extensions.Time.Testing;
using static CoffeeShop.Pos.Tests.KdsData;

namespace CoffeeShop.Pos.Tests;

/// <summary>The barista display's state (T21): columns, filter, timers, sounds, cancel, reconnect.</summary>
public sealed class TicketBoardTests : IDisposable
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 8, 14, 0, 0, TimeSpan.Zero));
    private readonly FakeFeed _feed = new();
    private readonly List<KdsTicket> _server = [];
    private readonly StubHandler _http;
    private readonly TicketBoard _board;

    public TicketBoardTests()
    {
        var (api, http, _) = TestData.Api(_clock);
        _http = http;
        _http.Respond = request => request.RequestUri!.AbsolutePath switch
        {
            "/api/barista/tickets" => StubHandler.Json(_server.ToList()),
            var path when path.EndsWith("/start", StringComparison.Ordinal) => StubHandler.Json(Act(path, TicketStatus.InProgress)),
            var path when path.EndsWith("/ready", StringComparison.Ordinal) => StubHandler.Json(Act(path, TicketStatus.Ready)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        _board = new TicketBoard(api, _feed, _clock);
    }

    private DateTimeOffset Now => _clock.GetUtcNow();

    [Fact]
    public async Task Tickets_go_to_their_column_oldest_first_and_the_station_filter_narrows_them()
    {
        var bar = Ticket(Now.AddMinutes(-2));
        var food = Ticket(Now.AddMinutes(-3), stations: "Food");
        var both = Ticket(Now.AddMinutes(-1), TicketStatus.InProgress, stations: "Bar,Food");
        var ready = Ticket(Now.AddMinutes(-4), TicketStatus.Ready);
        _server.AddRange([bar, food, both, ready]);

        await _board.StartAsync(Ct);

        Assert.Equal([food.Id, bar.Id], _board.Column(KdsColumn.New).Select(t => t.Id));
        Assert.Equal([both.Id], _board.Column(KdsColumn.InProgress).Select(t => t.Id));
        Assert.Equal([ready.Id], _board.Column(KdsColumn.Ready).Select(t => t.Id));
        _board.SetFilter(StationFilter.Food);
        Assert.Equal([food.Id], _board.Column(KdsColumn.New).Select(t => t.Id));
        Assert.Equal([both.Id], _board.Column(KdsColumn.InProgress).Select(t => t.Id));
        Assert.Empty(_board.Column(KdsColumn.Ready));
        Assert.Equal(2, _board.Count);
    }

    [Theory]
    [InlineData(0, AgeLevel.Normal)]
    [InlineData(179, AgeLevel.Normal)]
    [InlineData(180, AgeLevel.Warning)]
    [InlineData(299, AgeLevel.Warning)]
    [InlineData(300, AgeLevel.Late)]
    public async Task The_timer_turns_amber_at_3_minutes_and_red_at_5(int seconds, AgeLevel expected)
    {
        var ticket = Ticket(Now);
        _server.Add(ticket);
        await _board.StartAsync(Ct);

        _clock.Advance(TimeSpan.FromSeconds(seconds));

        Assert.Equal(expected, _board.Level(ticket));
        Assert.Equal(TimeSpan.FromSeconds(seconds), _board.Age(ticket));
    }

    [Fact]
    public async Task A_ready_ticket_stops_its_timer_and_is_never_red()
    {
        var ready = Ticket(Now.AddMinutes(-10), TicketStatus.Ready) with { ReadyAt = Now.AddMinutes(-6) };

        await _board.StartAsync(Ct);

        Assert.Equal(AgeLevel.Normal, _board.Level(ready));
        Assert.Equal(TimeSpan.FromMinutes(4), _board.Age(ready));
    }

    [Fact]
    public async Task Timers_use_the_server_clock()
    {
        var serverNow = Now.AddMinutes(4); // the tablet's clock is 4 minutes behind
        _http.Respond = _ =>
        {
            var response = StubHandler.Json(new[] { Ticket(serverNow.AddMinutes(-1)) });
            response.Headers.Date = serverNow;
            return response;
        };

        await _board.StartAsync(Ct);

        Assert.Equal(TimeSpan.FromMinutes(1), _board.Age(_board.Column(KdsColumn.New).Single()));
    }

    [Fact]
    public async Task A_new_ticket_chimes_once_and_only_for_this_displays_station()
    {
        var sounds = new List<KdsSound>();
        _board.Sound += sounds.Add;
        await _board.StartAsync(Ct);
        _board.SetFilter(StationFilter.Bar);
        var latte = Ticket(Now);

        _feed.Send(KdsHubClient.TicketCreated, latte);
        _feed.Send(KdsHubClient.TicketCreated, latte); // a repeat after a reconnect
        _feed.Send(KdsHubClient.TicketCreated, Ticket(Now, stations: "Food"));

        Assert.Equal([KdsSound.NewTicket], sounds);
        Assert.Single(_board.Column(KdsColumn.New));
    }

    [Fact]
    public async Task A_cancelled_ticket_stays_in_its_column_struck_through_for_30_seconds_with_its_own_tone()
    {
        var sounds = new List<KdsSound>();
        _board.Sound += sounds.Add;
        var ticket = Ticket(Now.AddMinutes(-1), TicketStatus.InProgress);
        _server.Add(ticket);
        await _board.StartAsync(Ct);

        _feed.Send(KdsHubClient.TicketCancelled, ticket with { Status = TicketStatus.Cancelled, CancelledAt = Now });

        Assert.Equal([KdsSound.Cancelled], sounds);
        Assert.Equal(TicketStatus.Cancelled, _board.Column(KdsColumn.InProgress).Single().Status);
        Assert.Equal(0, _board.Count);
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Single(_board.Column(KdsColumn.InProgress));
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(_board.Column(KdsColumn.InProgress));
    }

    [Fact]
    public async Task Updates_move_tickets_and_removed_or_done_tickets_leave()
    {
        var ticket = Ticket(Now);
        await _board.StartAsync(Ct);
        _feed.Send(KdsHubClient.TicketCreated, ticket);

        _feed.Send(KdsHubClient.TicketUpdated, ticket with { Status = TicketStatus.Ready, ReadyAt = Now });
        Assert.Single(_board.Column(KdsColumn.Ready));
        _feed.Send(KdsHubClient.TicketRemoved, ticket with { Status = TicketStatus.Done });

        Assert.Empty(_board.Column(KdsColumn.Ready));
    }

    [Fact]
    public async Task A_tap_starts_a_new_ticket_and_readies_one_in_progress()
    {
        var ticket = Ticket(Now);
        _server.Add(ticket);
        await _board.StartAsync(Ct);

        var started = await _board.AdvanceAsync(ticket, Ct);
        var ready = await _board.AdvanceAsync(started!, Ct);
        var nothing = await _board.AdvanceAsync(ready!, Ct);

        Assert.Equal(TicketStatus.Ready, ready!.Status);
        Assert.Null(nothing);
        Assert.Equal([$"/api/barista/tickets/{ticket.Id}/start", $"/api/barista/tickets/{ticket.Id}/ready"],
            _http.Calls.Where(c => c.Method == HttpMethod.Post).Select(c => c.Path));
        Assert.Single(_board.Column(KdsColumn.Ready));
    }

    [Fact]
    public async Task After_a_cut_the_dot_turns_amber_then_red_and_a_reconnect_reloads_the_list()
    {
        var old = Ticket(Now.AddMinutes(-1));
        _server.Add(old);
        await _board.StartAsync(Ct);
        _feed.Set(FeedState.Connected);
        await SettleAsync();
        Assert.Equal(ConnectionLevel.Online, _board.Connection);

        _feed.Set(FeedState.Reconnecting);
        Assert.Equal(ConnectionLevel.Reconnecting, _board.Connection);
        _clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(ConnectionLevel.Offline, _board.Connection);

        // While the line was down: the old ticket was started elsewhere and a new order came in.
        var fresh = Ticket(Now);
        _server[0] = old with { Status = TicketStatus.InProgress };
        _server.Add(fresh);
        _clock.Advance(TimeSpan.FromSeconds(20));
        _feed.Set(FeedState.Connected);
        await SettleAsync();

        Assert.Equal(ConnectionLevel.Online, _board.Connection);
        Assert.Equal([fresh.Id], _board.Column(KdsColumn.New).Select(t => t.Id));
        Assert.Equal([old.Id], _board.Column(KdsColumn.InProgress).Select(t => t.Id));
    }

    [Fact]
    public async Task A_failed_load_says_why_and_keeps_what_was_shown()
    {
        var ticket = Ticket(Now);
        _server.Add(ticket);
        await _board.StartAsync(Ct);
        _http.Respond = _ => StubHandler.Problem(HttpStatusCode.ServiceUnavailable, "Down for a moment.");

        await _board.LoadAsync(Ct);

        Assert.Equal("Down for a moment.", _board.Error);
        Assert.Single(_board.Column(KdsColumn.New));
    }

    private KdsTicket Act(string path, TicketStatus status)
    {
        var id = Guid.Parse(path.Split('/')[^2]);
        var index = _server.FindIndex(t => t.Id == id);
        var changed = _server[index] with { Status = status };
        _server[index] = changed;
        return changed;
    }

    private static async Task SettleAsync()
    {
        for (var i = 0; i < 5; i++)
        {
            await Task.Delay(10, Ct);
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _board.Dispose();
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Barista.Contracts.Events;
using CoffeeShop.Barista.Features.Tickets;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;

namespace CoffeeShop.Barista.Tests;

/// <summary>Consumers, ticket API and housekeeping of T19 against a real Postgres.</summary>
[Trait("Category", "Integration")]
[Collection(BaristaAppCollection.Name)]
public sealed class TicketTests(BaristaApp barista)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task OrderPlaced_creates_one_new_ticket_with_lines_tagged_by_station()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId, Station.Bar, Station.Food);

        var ticket = await barista.TicketAsync(placed.OrderId);
        Assert.Equal(TicketStatus.New, ticket.Status);
        Assert.True(ticket.Placed);
        Assert.Equal(placed.OrderNumber, ticket.OrderNumber);
        Assert.Equal("Ann", ticket.TicketLabel);
        Assert.Equal(placed.CustomerId, ticket.CustomerId);
        Assert.Equal(["Bar", "Food"], ticket.Stations);
        Assert.Equal([Station.Bar, Station.Food], ticket.LineList.Select(l => l.Station));
        Assert.Equal(["Oat milk", "Extra shot ×2"], ticket.LineList[0].Modifiers);
        Assert.Equal("extra hot", ticket.LineList[0].Notes);
    }

    [Fact]
    public async Task A_combo_heading_is_shown_but_routes_to_no_station()
    {
        var storeId = Guid.CreateVersion7();
        var comboId = Guid.CreateVersion7();
        var placed = BaristaApp.Placed(storeId) with
        {
            Lines =
            [
                BaristaApp.Line("Breakfast combo", Station.Bar, comboId: comboId, lineId: comboId),
                BaristaApp.Line("Bagel", Station.Food, comboId: comboId),
            ],
        };

        await barista.DeliverAsync(placed, placed.OrderId);

        var ticket = await barista.TicketAsync(placed.OrderId);
        Assert.Equal(["Food"], ticket.Stations);
        Assert.True(ticket.LineList[0].IsComboHeading);
    }

    [Fact]
    public async Task A_cancel_after_the_ticket_cancels_it_and_it_stays_visible_for_30_seconds()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var kds = await barista.BaristaAsync(storeId);

        await barista.DeliverAsync(new OrderCancelled(placed.OrderId, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = storeId }, placed.OrderId);

        Assert.Equal(TicketStatus.Cancelled, (await barista.TicketAsync(placed.OrderId)).Status);
        var active = await barista.GetActiveAsync(kds);
        Assert.Equal("Cancelled", Assert.Single(active.EnumerateArray()).GetProperty("status").GetString());

        await barista.AgeAsync(placed.OrderId, TimeSpan.FromSeconds(31));
        Assert.Empty((await barista.GetActiveAsync(kds)).EnumerateArray());
    }

    [Fact]
    public async Task A_cancel_before_the_order_is_placed_leaves_a_marker_and_the_late_ticket_is_ignored()
    {
        var storeId = Guid.CreateVersion7();
        var placed = BaristaApp.Placed(storeId, Station.Bar);
        var kds = await barista.BaristaAsync(storeId);

        await barista.DeliverAsync(new OrderCancelled(placed.OrderId, OrderCancelReason.PaymentAfterCancel, WasPaid: true) { StoreId = storeId }, placed.OrderId);
        await barista.DeliverAsync(placed, placed.OrderId);

        var ticket = await barista.TicketAsync(placed.OrderId);
        Assert.Equal(TicketStatus.Cancelled, ticket.Status);
        Assert.False(ticket.Placed);
        Assert.Empty(ticket.LineList);
        Assert.Empty((await barista.GetActiveAsync(kds)).EnumerateArray());
    }

    [Fact]
    public async Task A_cancel_after_done_changes_nothing()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var kds = await barista.BaristaAsync(storeId);
        using var ready = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{(await barista.TicketAsync(placed.OrderId)).Id}/ready");
        await barista.AgeAsync(placed.OrderId, TimeSpan.FromMinutes(3));
        await barista.Housekeeping.RunAsync(Ct);

        await barista.DeliverAsync(new OrderCancelled(placed.OrderId, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = storeId }, placed.OrderId);

        Assert.Equal(TicketStatus.Done, (await barista.TicketAsync(placed.OrderId)).Status);
    }

    [Fact]
    public async Task Start_and_ready_publish_exactly_one_event_each_even_when_pressed_twice()
    {
        var storeId = Guid.CreateVersion7();
        var staffId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId, staffId);

        foreach (var action in new[] { "start", "start", "ready", "ready", "start" })
        {
            using var response = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/{action}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var started = Assert.Single(await barista.OutboxAsync<OrderInProgress>(placed.OrderId));
        Assert.Equal(ticketId, started.TicketId);
        Assert.Equal(staffId, started.StartedByStaffId);
        Assert.Equal(storeId, started.StoreId);
        var ready = Assert.Single(await barista.OutboxAsync<OrderReady>(placed.OrderId));
        Assert.Equal(placed.OrderNumber, ready.OrderNumber);
        Assert.Equal(placed.CustomerId, ready.CustomerId);
        Assert.Equal(OrderChannel.Counter, ready.Channel);
        var ticket = await barista.TicketAsync(placed.OrderId);
        Assert.Equal(TicketStatus.Ready, ticket.Status);
        Assert.Equal(staffId, ticket.ReadyByStaffId);
    }

    [Fact]
    public async Task Concurrent_double_taps_publish_one_event()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready")));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        foreach (var response in responses)
        {
            response.Dispose();
        }

        Assert.Single(await barista.OutboxAsync<OrderReady>(placed.OrderId));
    }

    [Fact]
    public async Task The_active_list_is_oldest_first_and_the_station_filter_keeps_tickets_with_a_line_there()
    {
        var storeId = Guid.CreateVersion7();
        var bar = await barista.PlaceAsync(storeId, Station.Bar);
        var food = await barista.PlaceAsync(storeId, Station.Food);
        var both = await barista.PlaceAsync(storeId, Station.Food, Station.Bar);
        await barista.PlaceAsync(Guid.CreateVersion7(), Station.Food); // another store
        var kds = await barista.BaristaAsync(storeId);

        var all = await barista.GetActiveAsync(kds, "?status=active");
        var foodOnly = await barista.GetActiveAsync(kds, "?station=food");
        var barOnly = await barista.GetActiveAsync(kds, "?station=Bar");

        Assert.Equal([bar.OrderId, food.OrderId, both.OrderId], OrderIds(all));
        Assert.Equal([food.OrderId, both.OrderId], OrderIds(foodOnly));
        Assert.Equal([bar.OrderId, both.OrderId], OrderIds(barOnly));
        Assert.Equal(["Food", "Bar"], foodOnly[1].GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("station").GetString()));
    }

    [Theory]
    [InlineData("?station=grill")]
    [InlineData("?status=all")]
    public async Task Unknown_filters_are_rejected(string query)
    {
        var kds = await barista.BaristaAsync(Guid.CreateVersion7());

        using var response = await barista.SendAsync(kds, HttpMethod.Get, TicketEndpoints.Path + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_ticket_of_another_store_is_not_found()
    {
        var placed = await barista.PlaceAsync(Guid.CreateVersion7());
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var otherKds = await barista.BaristaAsync(Guid.CreateVersion7());

        using var response = await barista.SendAsync(otherKds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/start");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(await barista.OutboxAsync<OrderInProgress>(placed.OrderId));
    }

    [Fact]
    public async Task Undo_within_10_seconds_drops_the_unsent_event_and_reverts_the_ticket()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId);
        using var started = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/start");
        using var ready = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready");

        using var undo = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/undo");
        using var again = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/undo");

        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        Assert.Equal("InProgress", (await undo.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode); // one level of undo
        Assert.Empty(await barista.OutboxAsync<OrderReady>(placed.OrderId));
        Assert.Single(await barista.OutboxAsync<OrderInProgress>(placed.OrderId));
        var ticket = await barista.TicketAsync(placed.OrderId);
        Assert.Equal(TicketStatus.InProgress, ticket.Status);
        Assert.Null(ticket.ReadyAt);
    }

    [Fact]
    public async Task Undo_is_refused_after_10_seconds()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId);
        using var started = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/start");
        await barista.AgeAsync(placed.OrderId, TimeSpan.FromSeconds(11));

        using var undo = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/undo");

        Assert.Equal(HttpStatusCode.Conflict, undo.StatusCode);
        Assert.Single(await barista.OutboxAsync<OrderInProgress>(placed.OrderId));
    }

    [Fact]
    public async Task Undo_is_refused_once_the_event_was_relayed()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId);
        using var ready = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready");
        await barista.MarkSentAsync(placed.OrderId);

        using var undo = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/undo");

        Assert.Equal(HttpStatusCode.Conflict, undo.StatusCode);
        Assert.Equal(TicketStatus.Ready, (await barista.TicketAsync(placed.OrderId)).Status);
    }

    [Fact]
    public async Task Ready_tickets_become_done_after_2_minutes_and_recall_shows_them_again_without_an_event()
    {
        var storeId = Guid.CreateVersion7();
        var placed = await barista.PlaceAsync(storeId);
        var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
        var kds = await barista.BaristaAsync(storeId);
        using var ready = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready");
        Assert.Single((await barista.GetActiveAsync(kds)).EnumerateArray());

        await barista.AgeAsync(placed.OrderId, TimeSpan.FromMinutes(2));
        await barista.Housekeeping.RunAsync(Ct);
        Assert.Equal(TicketStatus.Done, (await barista.TicketAsync(placed.OrderId)).Status);
        Assert.Empty((await barista.GetActiveAsync(kds)).EnumerateArray());

        using var recall = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/recall");

        Assert.Equal(HttpStatusCode.OK, recall.StatusCode);
        Assert.Equal(TicketStatus.Ready, (await barista.TicketAsync(placed.OrderId)).Status);
        Assert.Single((await barista.GetActiveAsync(kds)).EnumerateArray());
        Assert.Single(await barista.OutboxAsync<OrderReady>(placed.OrderId));
    }

    [Fact]
    public async Task The_recent_list_shows_ready_and_done_tickets_of_the_last_30_minutes_newest_first()
    {
        var storeId = Guid.CreateVersion7();
        var kds = await barista.BaristaAsync(storeId);
        var old = await barista.PlaceAsync(storeId);
        var done = await barista.PlaceAsync(storeId);
        var ready = await barista.PlaceAsync(storeId);
        var waiting = await barista.PlaceAsync(storeId);
        foreach (var placed in new[] { old, done, ready })
        {
            var ticketId = (await barista.TicketAsync(placed.OrderId)).Id;
            using var response = await barista.SendAsync(kds, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready");
            response.EnsureSuccessStatusCode();
        }

        await barista.AgeAsync(old.OrderId, TimeSpan.FromMinutes(31));
        await barista.AgeAsync(done.OrderId, TimeSpan.FromMinutes(5));
        await barista.Housekeeping.RunAsync(Ct);

        var recent = await barista.GetActiveAsync(kds, "?status=recent");

        Assert.Equal([ready.OrderId, done.OrderId], OrderIds(recent));
        Assert.Equal(["Ready", "Done"], recent.EnumerateArray().Select(t => t.GetProperty("status").GetString()));
        Assert.DoesNotContain(waiting.OrderId, OrderIds(recent));
    }

    [Fact]
    public async Task Tickets_older_than_7_days_are_deleted()
    {
        var storeId = Guid.CreateVersion7();
        var old = await barista.PlaceAsync(storeId);
        var marker = BaristaApp.Placed(storeId);
        await barista.DeliverAsync(new OrderCancelled(marker.OrderId, OrderCancelReason.PaymentTimeout, WasPaid: false) { StoreId = storeId }, marker.OrderId);
        var recent = await barista.PlaceAsync(storeId);
        await barista.AgeAsync(old.OrderId, TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        await barista.AgeAsync(marker.OrderId, TimeSpan.FromDays(8));

        var (_, purged) = await barista.Housekeeping.RunAsync(Ct);

        Assert.True(purged >= 2);
        await Assert.ThrowsAsync<InvalidOperationException>(() => barista.TicketAsync(old.OrderId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => barista.TicketAsync(marker.OrderId));
        Assert.Equal(TicketStatus.New, (await barista.TicketAsync(recent.OrderId)).Status);
    }

    [Theory]
    [InlineData(CoffeeShopRoles.KdsDevice, null, HttpStatusCode.OK)]
    [InlineData(CoffeeShopRoles.Barista, null, HttpStatusCode.OK)]
    [InlineData(CoffeeShopRoles.Manager, null, HttpStatusCode.OK)]
    [InlineData(CoffeeShopRoles.Cashier, null, HttpStatusCode.Forbidden)]
    [InlineData(CoffeeShopRoles.PosDevice, null, HttpStatusCode.Forbidden)]
    [InlineData(CoffeeShopRoles.PosDevice, CoffeeShopRoles.Cashier, HttpStatusCode.Forbidden)]
    public async Task Tickets_need_the_kitchen_policy(string role, string? staffRole, HttpStatusCode expected)
    {
        var storeId = Guid.CreateVersion7();
        var caller = role is CoffeeShopRoles.KdsDevice or CoffeeShopRoles.PosDevice ? TestCaller.Device(storeId, role) : TestCaller.User(role, storeId);
        if (staffRole is not null)
        {
            caller = await caller.WithStaffAsync(barista.Tokens, Guid.CreateVersion7(), staffRole, Ct);
        }

        using var response = await barista.SendAsync(caller, HttpMethod.Get, TicketEndpoints.Path);

        Assert.Equal(expected, response.StatusCode);
    }

    private static Guid[] OrderIds(JsonElement tickets) => [.. tickets.EnumerateArray().Select(t => t.GetProperty("orderId").GetGuid())];
}

using System.Diagnostics;
using System.Net;
using System.Text.Json;
using CoffeeShop.Barista.Features.Tickets;
using CoffeeShop.Ordering.Contracts.Events;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace CoffeeShop.Barista.Tests;

/// <summary>Barista displays get ticket changes on <c>/hubs/kds</c> within a second (T19 acceptance 1).</summary>
[Trait("Category", "Integration")]
[Collection(BaristaAppCollection.Name)]
public sealed class KdsHubTests(BaristaApp barista)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_display_receives_created_updated_cancelled_and_removed_for_its_store_only()
    {
        var storeId = Guid.CreateVersion7();
        var received = new List<(string Method, JsonElement Ticket)>();
        var signal = new SemaphoreSlim(0);
        await using var kds = barista.Connect(TestCaller.Device(storeId, CoffeeShopRoles.KdsDevice));
        await using var otherStore = barista.Connect(TestCaller.Device(Guid.CreateVersion7(), CoffeeShopRoles.KdsDevice));
        var otherReceived = 0;
        foreach (var method in new[] { KdsHub.TicketCreated, KdsHub.TicketUpdated, KdsHub.TicketCancelled, KdsHub.TicketRemoved })
        {
            kds.On<JsonElement>(method, ticket =>
            {
                lock (received)
                {
                    received.Add((method, ticket));
                }

                signal.Release();
            });
            otherStore.On<JsonElement>(method, _ => Interlocked.Increment(ref otherReceived));
        }

        await kds.StartAsync(Ct);
        await otherStore.StartAsync(Ct);
        var caller = await barista.BaristaAsync(storeId);

        var stopwatch = Stopwatch.StartNew();
        var first = await barista.PlaceAsync(storeId);
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "TicketCreated within 1 s");
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1));
        var ticketId = (await barista.TicketAsync(first.OrderId)).Id;

        using (await barista.SendAsync(caller, HttpMethod.Post, $"{TicketEndpoints.Path}/{ticketId}/ready"))
        {
            Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "TicketUpdated within 1 s");
        }

        await barista.AgeAsync(first.OrderId, TimeSpan.FromMinutes(2));
        await barista.Housekeeping.RunAsync(Ct);
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "TicketRemoved within 1 s");

        var second = await barista.PlaceAsync(storeId);
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "second TicketCreated within 1 s");
        await barista.DeliverAsync(new OrderCancelled(second.OrderId, OrderCancelReason.CancelledByStaff, WasPaid: true) { StoreId = storeId }, second.OrderId);
        Assert.True(await signal.WaitAsync(TimeSpan.FromSeconds(1), Ct), "TicketCancelled within 1 s");

        lock (received)
        {
            Assert.Equal(
                [(KdsHub.TicketCreated, "New"), (KdsHub.TicketUpdated, "Ready"), (KdsHub.TicketRemoved, "Done"), (KdsHub.TicketCreated, "New"), (KdsHub.TicketCancelled, "Cancelled")],
                received.Select(r => (r.Method, r.Ticket.GetProperty("status").GetString())));
            Assert.Equal(first.OrderId, received[0].Ticket.GetProperty("orderId").GetGuid());
            Assert.Equal("Bar", received[0].Ticket.GetProperty("lines")[0].GetProperty("station").GetString());
        }

        Assert.Equal(0, otherReceived);
    }

    [Fact]
    public async Task The_hub_needs_the_kitchen_policy()
    {
        await using var pos = barista.Connect(TestCaller.Device(Guid.CreateVersion7(), CoffeeShopRoles.PosDevice));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => pos.StartAsync(Ct));

        Assert.Contains(((int)HttpStatusCode.Forbidden).ToString(System.Globalization.CultureInfo.InvariantCulture), error.Message, StringComparison.Ordinal);
    }
}

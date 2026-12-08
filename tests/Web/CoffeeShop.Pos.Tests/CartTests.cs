using System.Net;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Orders;
using Microsoft.Extensions.Time.Testing;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

public sealed class CartTests
{
    private readonly FakeTimeProvider _clock = new();

    [Fact]
    public void Items_cannot_be_added_before_for_here_or_to_go()
    {
        var (api, _, _) = Api(_clock);
        using var cart = new Cart(api, _clock);

        Assert.Throws<InvalidOperationException>(() => cart.Add(Line()));
    }

    [Fact]
    public async Task One_quote_is_asked_300_ms_after_the_last_change_and_its_totals_are_shown()
    {
        var (api, http, _) = Api(_clock);
        http.Respond = _ => StubHandler.Json(Quote(9.00m, 0.80m));
        using var cart = new Cart(api, _clock);
        cart.SetMode(ConsumptionMode.ToGo);

        cart.Add(Line());
        _clock.Advance(TimeSpan.FromMilliseconds(200));
        cart.Add(Line());
        _clock.Advance(TimeSpan.FromMilliseconds(299));
        Assert.Empty(http.Calls);
        Assert.Equal(QuoteState.Pending, cart.QuoteState);
        Assert.False(cart.CanPay);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await cart.QuoteTask;

        var call = Assert.Single(http.Calls);
        Assert.Equal("/api/ordering/orders/quote", call.Path);
        Assert.Contains("\"consumptionMode\":\"ToGo\"", call.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("price", call.Body, StringComparison.OrdinalIgnoreCase); // the client never sends prices
        Assert.Equal(QuoteState.Ready, cart.QuoteState);
        Assert.Equal(9.80m, cart.Quote!.Total);
        Assert.True(cart.CanPay);
    }

    [Fact]
    public async Task A_sold_out_answer_removes_the_line_with_a_notice_and_requotes()
    {
        var (api, http, _) = Api(_clock);
        using var cart = new Cart(api, _clock);
        cart.SetMode(ConsumptionMode.DineIn);
        var latte = Line();
        var croissant = Line(Croissant.Id, "Croissant");
        http.Respond = request => http.Calls.Count == 1
            ? StubHandler.Problem(HttpStatusCode.Conflict, "Some items or options are not available.", new[] { new { menuItemId = Croissant.Id } })
            : StubHandler.Json(Quote(5.25m, 0.47m));
        cart.Add(latte);
        cart.Add(croissant);

        await SettleAsync(cart); // 409: the croissant goes, then a second quote

        Assert.Equal([latte.LineId], cart.Lines.Select(l => l.LineId));
        Assert.Equal(["Croissant"], cart.RemovedNotice);
        Assert.Equal(QuoteState.Ready, cart.QuoteState);
        Assert.Equal(2, http.Calls.Count);
    }

    [Fact]
    public async Task A_failed_quote_blocks_pay_and_says_why()
    {
        var (api, http, _) = Api(_clock);
        http.Respond = _ => StubHandler.Problem(HttpStatusCode.ServiceUnavailable, "The menu copy is still loading; try again in a few seconds.");
        using var cart = new Cart(api, _clock);
        cart.SetMode(ConsumptionMode.ToGo);
        cart.Add(Line());

        _clock.Advance(Cart.QuoteDelay);
        await cart.QuoteTask;

        Assert.Equal(QuoteState.Failed, cart.QuoteState);
        Assert.Equal("The menu copy is still loading; try again in a few seconds.", cart.QuoteError);
        Assert.False(cart.CanPay);
    }

    [Fact]
    public void Quantity_zero_removes_a_line_and_clear_starts_a_new_order()
    {
        var (api, _, _) = Api(_clock);
        using var cart = new Cart(api, _clock);
        cart.SetMode(ConsumptionMode.ToGo);
        var line = Line();
        cart.Add(line);
        var orderId = cart.OrderId;

        cart.ChangeQuantity(line.LineId, -1);
        Assert.Empty(cart.Lines);

        cart.Clear();
        Assert.Null(cart.Mode);
        Assert.NotEqual(orderId, cart.OrderId);
    }

    /// <summary>Moves the clock until no quote is pending (a quote may schedule the next one synchronously).</summary>
    private async Task SettleAsync(Cart cart)
    {
        for (var i = 0; i < 20 && cart.QuoteState == QuoteState.Pending; i++)
        {
            _clock.Advance(Cart.QuoteDelay);
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }

        await cart.QuoteTask;
    }

    private static CartLine Line(Guid? itemId = null, string name = "Latte") =>
        new(Guid.CreateVersion7(), itemId ?? Latte.Id, name, "M", "Medium", 1, [new CartOption(Oat, "Oat milk")], null);
}

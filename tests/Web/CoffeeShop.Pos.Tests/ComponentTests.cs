using Bunit;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Pos.Components;
using CoffeeShop.Pos.Orders;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MudBlazor.Services;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

/// <summary>bUnit tests of the order screens' components (T20): modifier selection and the cart.</summary>
public sealed class ComponentTests : BunitContext
{
    private readonly FakeTimeProvider _clock = new();

    public ComponentTests()
    {
        Services.AddMudServices();
        JSInterop.Mode = JSRuntimeMode.Loose;
    }

    [Fact]
    public void Add_is_disabled_until_the_required_milk_is_chosen_and_adds_the_chosen_line()
    {
        CartLine? added = null;
        var picker = Render<ModifierPicker>(p => p
            .Add(c => c.Selection, new ModifierSelection(Latte, Groups))
            .Add(c => c.OnAdd, line => added = line));

        Assert.True(picker.Find("[data-test=modifier-add]").HasAttribute("disabled"));
        Assert.Equal("Choose 1 Milk", picker.Find("[data-test=problem]").TextContent);

        picker.Find("[data-test='size-M']").Click();
        picker.Find("[data-test='option-Oat milk']").Click();
        picker.Find("[data-test='option-Extra shot']").Click();
        picker.Find("[data-test=qty-plus]").Click();

        Assert.False(picker.Find("[data-test=modifier-add]").HasAttribute("disabled"));
        Assert.Contains("gluten", picker.Find("[data-test=allergens]").TextContent, StringComparison.Ordinal);
        picker.Find("[data-test=modifier-add]").Click();

        Assert.NotNull(added);
        Assert.Equal(("M", 2), (added.SizeCode, added.Quantity));
        Assert.Equal(["Oat milk", "Extra shot"], added.Options.Select(o => o.Name));
    }

    [Fact]
    public void A_sold_out_option_is_shown_but_disabled()
    {
        var picker = Render<ModifierPicker>(p => p.Add(c => c.Selection, new ModifierSelection(Latte, Groups)));

        var caramel = picker.Find("[data-test='option-Caramel syrup']");

        Assert.True(caramel.HasAttribute("disabled"));
        Assert.Contains("sold out", caramel.TextContent, StringComparison.Ordinal);
    }

    [Fact]
    public void For_here_and_to_go_are_the_first_choice()
    {
        ConsumptionMode? chosen = null;
        var chooser = Render<ModeChooser>(p => p.Add(c => c.OnChosen, mode => chosen = mode));

        chooser.Find("[data-test=mode-to-go]").Click();

        Assert.Equal(ConsumptionMode.ToGo, chosen);
    }

    [Fact]
    public async Task The_cart_shows_the_servers_totals_and_card_and_cash_only_once_they_are_in()
    {
        var (api, http, staff) = Api(_clock);
        Services.AddSingleton(staff);
        Services.AddSingleton(new PosState(api));
        using var cart = new Cart(api, _clock);
        var lineId = Guid.CreateVersion7();
        http.Respond = _ => StubHandler.Json(Quote(10.40m, 0.92m, new Web.Shared.OrderLineResponse(
            lineId, Latte.Id, "Latte", "M", 1, 5.25m, [], 0m, 10.40m, TaxCategory.PreparedFoodAndDrink, true, null, Station.Bar, null)));
        cart.SetMode(ConsumptionMode.ToGo);
        cart.Add(new CartLine(lineId, Latte.Id, "Latte", "M", "Medium", 1, [new CartOption(Oat, "Oat milk")], null));
        var panel = Render<CartPanel>(p => p.Add(c => c.Cart, cart));

        Assert.Equal("…", panel.Find("[data-test=total]").TextContent);
        Assert.True(panel.Find("[data-test=pay-card]").HasAttribute("disabled"));

        _clock.Advance(Cart.QuoteDelay);
        await cart.QuoteTask;

        panel.WaitForAssertion(() => Assert.Equal("11.32", panel.Find("[data-test=total]").TextContent));
        Assert.Equal("0.92", panel.Find("[data-test=tax]").TextContent);
        Assert.Equal("10.40", panel.Find("[data-test=line-total]").TextContent);
        Assert.False(panel.Find("[data-test=pay-card]").HasAttribute("disabled"));
        Assert.False(panel.Find("[data-test=pay-cash]").HasAttribute("disabled"));
        Assert.Empty(panel.FindAll("[data-test=paper-slip]")); // paper slips are for managers
        Assert.Equal(panel.Find("[data-test=pay-card]").ClassName, panel.Find("[data-test=pay-cash]").ClassName); // same size and look
        Assert.DoesNotContain("fee", panel.Markup, StringComparison.OrdinalIgnoreCase); // never a surcharge line
    }
}

using CoffeeShop.Pos.Orders;
using static CoffeeShop.Pos.Tests.TestData;

namespace CoffeeShop.Pos.Tests;

public sealed class ModifierSelectionTests
{
    [Fact]
    public void A_required_group_blocks_the_line_until_an_option_is_chosen()
    {
        var selection = new ModifierSelection(Latte, Groups);

        Assert.False(selection.IsValid);
        Assert.Equal(["Choose 1 Milk"], selection.Problems);

        Assert.True(selection.Toggle(Milk, Oat));

        Assert.True(selection.IsValid);
        Assert.Empty(selection.Problems);
    }

    [Fact]
    public void A_choose_one_group_switches_to_the_tapped_option()
    {
        var selection = new ModifierSelection(Latte, Groups);

        selection.Toggle(Milk, Whole);
        selection.Toggle(Milk, Oat);

        Assert.False(selection.IsSelected(Milk, Whole));
        Assert.True(selection.IsSelected(Milk, Oat));
        Assert.Equal(1, selection.Count(Milk));
    }

    [Fact]
    public void A_full_group_ignores_more_taps_and_a_second_tap_clears_an_option()
    {
        var extras = ExtrasGroup with { MaxSelect = 1, Options = [.. ExtrasGroup.Options.Take(2)] };
        var selection = new ModifierSelection(Latte, new Dictionary<Guid, Catalog.Contracts.MenuModifierGroupDto> { [Milk] = MilkGroup, [Extras] = extras with { MaxSelect = 2 } });
        var oneOnly = new ModifierSelection(Latte, new Dictionary<Guid, Catalog.Contracts.MenuModifierGroupDto> { [Milk] = MilkGroup, [Extras] = extras });

        Assert.True(selection.Toggle(Extras, Shot));
        Assert.True(selection.Toggle(Extras, Vanilla));
        Assert.Equal(2, selection.Count(Extras));
        Assert.True(oneOnly.Toggle(Extras, Shot));
        Assert.True(oneOnly.Toggle(Extras, Vanilla)); // max 1 behaves like choose-one
        Assert.Equal(1, oneOnly.Count(Extras));

        var full = new ModifierSelection(Latte, new Dictionary<Guid, Catalog.Contracts.MenuModifierGroupDto> { [Extras] = ExtrasGroup with { MaxSelect = 2, Options = [.. ExtrasGroup.Options.Take(2), ExtrasGroup.Options[0] with { Id = Guid.CreateVersion7(), Name = "Honey" }] } });
        var honey = full.Groups[0].Options[2].Id;
        full.Toggle(Extras, Shot);
        full.Toggle(Extras, Vanilla);
        Assert.False(full.Toggle(Extras, honey)); // group full: the tap is ignored
        Assert.Equal(2, full.Count(Extras));

        Assert.True(selection.Toggle(Extras, Shot)); // a second tap clears it
        Assert.Equal(1, selection.Count(Extras));
        Assert.False(selection.IsSelected(Extras, Shot));
    }

    [Fact]
    public void A_sold_out_option_cannot_be_chosen()
    {
        var selection = new ModifierSelection(Latte, Groups);

        Assert.False(selection.Toggle(Extras, Caramel));
        Assert.False(selection.IsSelected(Extras, Caramel));
    }

    [Fact]
    public void Allergens_are_the_items_plus_the_chosen_options()
    {
        var selection = new ModifierSelection(Latte, Groups);
        Assert.Equal(["soy"], selection.Allergens);

        selection.Toggle(Milk, Oat);

        Assert.Equal(["gluten", "soy"], selection.Allergens);
    }

    [Fact]
    public void The_line_carries_size_options_quantity_and_note_but_no_price()
    {
        var selection = new ModifierSelection(Latte, Groups) { SizeCode = "M", Notes = "  extra hot " };
        selection.Toggle(Milk, Oat);
        selection.Toggle(Extras, Shot);
        selection.ChangeQuantity(+1);

        var line = selection.ToLine();

        Assert.Equal((Latte.Id, "M", "Medium", 2, "extra hot"), (line.MenuItemId, line.SizeCode, line.SizeName, line.Quantity, line.Notes));
        Assert.Equal([Oat, Shot], line.Options.Select(o => o.OptionId));
    }

    [Fact]
    public void The_first_size_is_preselected()
    {
        Assert.Equal("S", new ModifierSelection(Latte, Groups).SizeCode);
    }
}

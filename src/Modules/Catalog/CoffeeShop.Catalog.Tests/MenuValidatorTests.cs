using CoffeeShop.Catalog.Features.Menu;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Catalog.Tests;

/// <summary>Input rules of the menu admin API (T16 acceptance 2, unit level).</summary>
public sealed class MenuValidatorTests
{
    private static readonly Guid Category = Guid.CreateVersion7();

    private static ItemRequest Latte => new(
        Id: null,
        CategoryId: Category,
        Name: "Latte",
        Description: "Espresso with steamed milk",
        TaxCategory: nameof(TaxCategory.PreparedFoodAndDrink),
        Station: null,
        IsCombo: false,
        Calories: 190,
        Allergens: ["milk"],
        Sizes: [new SizeRequest("S", "Small", 4.00m), new SizeRequest("M", "Medium", 4.50m), new SizeRequest("L", "Large", 5.00m)],
        ModifierGroupIds: [],
        ComboComponents: null);

    [Fact]
    public void A_valid_item_has_no_errors_and_defaults_to_the_bar()
    {
        var errors = MenuValidator.Item(Latte, out var taxCategory, out var station);

        Assert.Empty(errors);
        Assert.Equal(TaxCategory.PreparedFoodAndDrink, taxCategory);
        Assert.Equal(Station.Bar, station);
    }

    private static readonly (string Field, ItemRequest Body)[] InvalidItemCases =
    [
        ("sizes", Latte with { Sizes = [] }),
        ("sizes[0].price", Latte with { Sizes = [new SizeRequest("M", "Medium", -0.01m)] }),
        ("sizes[0].sizeCode", Latte with { Sizes = [new SizeRequest("", "Medium", 1m)] }),
        ("sizes", Latte with { Sizes = [new SizeRequest("M", "Medium", 1m), new SizeRequest("M", "Medium", 2m)] }),
        ("name", Latte with { Name = new string('x', 61) }),
        ("name", Latte with { Name = " " }),
        ("description", Latte with { Description = new string('x', 301) }),
        ("taxCategory", Latte with { TaxCategory = null }),
        ("taxCategory", Latte with { TaxCategory = "Coffee" }),
        ("taxCategory", Latte with { TaxCategory = "0" }),
        ("station", Latte with { Station = "Kitchen" }),
        ("categoryId", Latte with { CategoryId = null }),
        ("calories", Latte with { Calories = -1 }),
        ("allergens", Latte with { Allergens = [""] }),
        ("modifierGroupIds", Latte with { ModifierGroupIds = [Category, Category] }),
        ("comboComponents", Latte with { IsCombo = true }),
        ("comboComponents", Latte with { ComboComponents = [new ComboComponentRequest(Guid.CreateVersion7(), null, 1)] }),
        ("comboComponents[0].quantity", Latte with { IsCombo = true, ComboComponents = [new ComboComponentRequest(Guid.CreateVersion7(), null, 0)] }),
    ];

    public static TheoryData<int> InvalidItems => [.. Enumerable.Range(0, InvalidItemCases.Length)];

    [Theory]
    [MemberData(nameof(InvalidItems))]
    public void An_invalid_item_names_the_field(int index)
    {
        var (field, body) = InvalidItemCases[index];

        var errors = MenuValidator.Item(body, out _, out _);

        Assert.Contains(field, errors.Keys);
    }

    private static readonly (string Field, ModifierGroupRequest Body)[] InvalidGroupCases =
    [
        ("minSelect", Group with { MinSelect = 2, MaxSelect = 1 }),
        ("minSelect", Group with { MinSelect = -1 }),
        ("maxSelect", Group with { MaxSelect = 0 }),
        ("minSelect", Group with { MinSelect = 3, MaxSelect = 3 }),
        ("options", Group with { Options = [] }),
        ("options[0].priceDelta", Group with { Options = [new ModifierOptionRequest(null, "Oat milk", -1m, null, null)] }),
        ("name", Group with { Name = null }),
    ];

    public static TheoryData<int> InvalidGroups => [.. Enumerable.Range(0, InvalidGroupCases.Length)];

    private static ModifierGroupRequest Group => new(
        null, "Milk", 0, 1, [new ModifierOptionRequest(null, "Oat milk", 0.75m, ["oats"], null), new ModifierOptionRequest(null, "Whole milk", 0m, ["milk"], null)]);

    [Fact]
    public void A_valid_group_has_no_errors() => Assert.Empty(MenuValidator.ModifierGroup(Group));

    [Theory]
    [MemberData(nameof(InvalidGroups))]
    public void An_invalid_group_names_the_field(int index) =>
        Assert.Contains(InvalidGroupCases[index].Field, MenuValidator.ModifierGroup(InvalidGroupCases[index].Body).Keys);

    [Fact]
    public void A_recipe_must_use_the_item_sizes_known_units_and_the_item_options()
    {
        var option = Guid.CreateVersion7();
        var beans = Guid.CreateVersion7();
        var sizes = new HashSet<string>(StringComparer.Ordinal) { "S", "M" };
        var options = new HashSet<Guid> { option };

        var valid = new RecipeRequest(
            [new RecipeSizeRequest("S", [new RecipeLineRequest(beans, 18m, "g")])],
            [new ModifierEffectRequest(option, beans, 18m, null)]);
        var invalid = new RecipeRequest(
            [new RecipeSizeRequest("XL", [new RecipeLineRequest(beans, 0m, "oz")])],
            [new ModifierEffectRequest(Guid.CreateVersion7(), beans, 0m, null)]);

        Assert.Empty(MenuValidator.Recipe(valid, sizes, options));
        Assert.Equal(
            ["modifierEffects[0].optionId", "modifierEffects[0].quantityDelta", "sizes[0].ingredients[0].quantity", "sizes[0].ingredients[0].unit", "sizes[0].sizeCode"],
            MenuValidator.Recipe(invalid, sizes, options).Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Availability_needs_the_flag()
    {
        Assert.Contains("isAvailable", MenuValidator.Availability(new AvailabilityRequest(null, "out of oat milk")).Keys);
        Assert.Empty(MenuValidator.Availability(new AvailabilityRequest(false, null)));
    }
}

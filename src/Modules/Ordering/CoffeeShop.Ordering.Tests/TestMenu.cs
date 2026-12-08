using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Ordering.Tests;

/// <summary>Menu and store data as Catalog publishes it: the worked example of T18 (NYC, 8.875 %).</summary>
internal sealed class TestMenu
{
    public static readonly DateOnly RateStart = new(2026, 1, 1);

    public TestMenu(Guid? storeId = null) => StoreId = storeId ?? Guid.CreateVersion7();

    public Guid StoreId { get; }

    public Guid OatMilk { get; } = Guid.CreateVersion7();

    public Guid WholeMilk { get; } = Guid.CreateVersion7();

    public Guid ExtraShot { get; } = Guid.CreateVersion7();

    public Guid Vanilla { get; } = Guid.CreateVersion7();

    public Guid MilkGroup { get; } = Guid.CreateVersion7();

    public Guid ExtrasGroup { get; } = Guid.CreateVersion7();

    public MenuItemChanged Latte => field ??= Item("Latte", TaxCategory.PreparedFoodAndDrink, [new("S", "Small", 4.50m), new("M", "Medium", 5.25m), new("L", "Large", 5.95m)]) with
    {
        ModifierGroups =
        [
            new ModifierGroup(MilkGroup, "Milk", 0, 1, [new(WholeMilk, "Whole milk", 0m, ["milk"]), new(OatMilk, "Oat milk", 0.75m, [])]),
            new ModifierGroup(ExtrasGroup, "Extras", 0, 3, [new(ExtraShot, "Extra shot", 0.90m, []), new(Vanilla, "Vanilla syrup", 0.60m, [], IsAvailable: false)]),
        ],
    };

    public MenuItemChanged BagelDozen => field ??= Item("Dozen bagels", TaxCategory.PackagedGroceryFood, [new("12", "Dozen", 14.00m)], Station.Food);

    public MenuItemChanged Croissant => field ??= Item("Croissant", TaxCategory.PreparedFoodAndDrink, [new("R", "Regular", 3.75m)], Station.Food);

    public MenuItemChanged Mug => field ??= Item("Mug", TaxCategory.NonFood, [new("R", "Regular", 12.00m)]);

    public MenuItemChanged Water => field ??= Item("Bottled water", TaxCategory.PackagedGroceryFood, [new("R", "Regular", 2.00m)]);

    public MenuItemChanged SoldOut => field ??= Item("Pumpkin loaf", TaxCategory.PreparedFoodAndDrink, [new("R", "Regular", 4.00m)], Station.Food) with { IsAvailable = false };

    /// <summary>Breakfast combo: latte M + dozen bagels for $18.00.</summary>
    public MenuItemChanged Combo => field ??= Item("Breakfast combo", TaxCategory.PreparedFoodAndDrink, [new("R", "Regular", 18.00m)]) with
    {
        IsCombo = true,
        ComboComponents = [new ComboComponent(Latte.MenuItemId, "M", 1), new ComboComponent(BagelDozen.MenuItemId, null, 1)],
    };

    /// <summary>Two packaged waters: exempt to go, so the combo is too.</summary>
    public MenuItemChanged WaterPack => field ??= Item("Water two-pack", TaxCategory.PackagedGroceryFood, [new("R", "Regular", 3.50m)]) with
    {
        IsCombo = true,
        ComboComponents = [new ComboComponent(Water.MenuItemId, "R", 2)],
    };

    public IReadOnlyList<MenuItemChanged> Items => [Latte, BagelDozen, Croissant, Mug, Water, SoldOut, Combo, WaterPack];

    public Dictionary<Guid, MenuItemChanged> Lookup => Items.ToDictionary(i => i.MenuItemId);

    public StoreSettingsChanged Store(params TaxRate[] rates) => new(
        "Test store", "America/New_York", "USD",
        rates.Length > 0 ? rates : [new TaxRate(0.08875m, RateStart)],
        Rules(),
        100m, 0.05m, "CA-123", null, new TimeOnly(4, 0), Version: 1)
    { StoreId = StoreId };

    /// <summary>NY rules as the T17 seed proposes them: packaged groceries to go and NotTaxable are exempt.</summary>
    public static IReadOnlyList<TaxRule> Rules() =>
    [
        .. Enum.GetValues<TaxCategory>().SelectMany(c => Enum.GetValues<ConsumptionMode>().Select(m => new TaxRule(
            c, m, !(c == TaxCategory.NotTaxable || (c == TaxCategory.PackagedGroceryFood && m == ConsumptionMode.ToGo))))),
    ];

    private MenuItemChanged Item(string name, TaxCategory category, IReadOnlyList<MenuItemSize> sizes, Station station = Station.Bar) => new(
        Guid.CreateVersion7(), Guid.Empty, "Test", name, null, category, false, null, sizes, [], [], null, station, IsAvailable: true, IsDeleted: false, Version: 1)
    { StoreId = StoreId };
}

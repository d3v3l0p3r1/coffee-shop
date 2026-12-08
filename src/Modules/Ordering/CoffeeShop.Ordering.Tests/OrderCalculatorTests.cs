using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Ordering.Features.Orders;

namespace CoffeeShop.Ordering.Tests;

public sealed class OrderCalculatorTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);
    private readonly TestMenu _menu = new();

    [Fact]
    public void Worked_example_to_go_taxes_only_the_latte()
    {
        var order = Price(ConsumptionMode.ToGo, Line(_menu.Latte, "M", modifiers: [new(_menu.OatMilk)]), Line(_menu.BagelDozen, "12"));

        Assert.Equal((6.00m, 14.00m, 0.53m, 20.53m), (order.TaxableSubtotal, order.ExemptSubtotal, order.TaxTotal, order.Total));
        Assert.Equal((20.00m, 0m, 0.08875m), (order.Subtotal, order.DiscountTotal, order.TaxRate));
        Assert.Equal([true, false], order.Lines.Select(l => l.Taxable));
        Assert.Equal([6.00m, 14.00m], order.Lines.Select(l => l.LineTotal));
        Assert.Equal(new OrderLineModifier(_menu.OatMilk, "Oat milk", 0.75m, 1), Assert.Single(order.Lines[0].Modifiers));
    }

    [Fact]
    public void Worked_example_dine_in_taxes_everything()
    {
        var order = Price(ConsumptionMode.DineIn, Line(_menu.Latte, "M", modifiers: [new(_menu.OatMilk)]), Line(_menu.BagelDozen, "12"));

        Assert.Equal((20.00m, 0m, 1.78m, 21.78m), (order.TaxableSubtotal, order.ExemptSubtotal, order.TaxTotal, order.Total));
    }

    [Theory]
    [InlineData(TaxCategory.PreparedFoodAndDrink, ConsumptionMode.ToGo, true)]
    [InlineData(TaxCategory.PreparedFoodAndDrink, ConsumptionMode.DineIn, true)]
    [InlineData(TaxCategory.PackagedGroceryFood, ConsumptionMode.ToGo, false)]
    [InlineData(TaxCategory.PackagedGroceryFood, ConsumptionMode.DineIn, true)]
    [InlineData(TaxCategory.NonFood, ConsumptionMode.ToGo, true)]
    [InlineData(TaxCategory.NonFood, ConsumptionMode.DineIn, true)]
    [InlineData(TaxCategory.NotTaxable, ConsumptionMode.ToGo, false)]
    [InlineData(TaxCategory.NotTaxable, ConsumptionMode.DineIn, false)]
    public void Taxable_follows_the_store_rule_of_category_and_mode(TaxCategory category, ConsumptionMode mode, bool taxable)
    {
        var item = _menu.Mug with { TaxCategory = category };

        var order = Price(mode, [item], Line(item, "R"));

        Assert.Equal(taxable, order.Lines.Single().Taxable);
        Assert.Equal(taxable ? 1.07m : 0m, order.TaxTotal); // 12.00 × 8.875 % = 1.065 → 1.07 (half up)
    }

    [Fact]
    public void Rules_are_read_from_the_store_not_hard_coded()
    {
        var store = _menu.Store() with { TaxRules = [new TaxRule(TaxCategory.PackagedGroceryFood, ConsumptionMode.ToGo, true)] };

        var order = OrderCalculator.Price(Input(ConsumptionMode.ToGo, Line(_menu.BagelDozen, "12")), _menu.Lookup, store, Today).Order!;

        Assert.True(order.Lines.Single().Taxable);
    }

    [Fact]
    public void A_combo_is_taxable_as_a_whole_when_any_component_is_and_its_components_follow_at_price_zero()
    {
        var order = Price(ConsumptionMode.ToGo, Line(_menu.Combo, "R", quantity: 2));

        var combo = order.Lines[0];
        Assert.Equal((36.00m, true, combo.LineId), (combo.LineTotal, combo.Taxable, combo.ComboId));
        Assert.Equal((36.00m, 0m, 3.20m), (order.TaxableSubtotal, order.ExemptSubtotal, order.TaxTotal)); // 3.195 → 3.20
        Assert.Equal(
            [("Latte", "M", 2, Station.Bar), ("Dozen bagels", "12", 2, Station.Food)],
            order.Lines.Skip(1).Select(l => (l.Name, l.SizeCode, l.Quantity, l.Station)));
        Assert.All(order.Lines.Skip(1), l => Assert.Equal((0m, 0m, combo.LineId, true), (l.UnitPrice, l.LineTotal, l.ComboId, l.Taxable)));
        Assert.Equal([OrderCalculator.ComponentLineId(combo.LineId, 0), OrderCalculator.ComponentLineId(combo.LineId, 1)], order.Lines.Skip(1).Select(l => l.LineId));
    }

    [Fact]
    public void A_combo_of_exempt_components_is_exempt()
    {
        var order = Price(ConsumptionMode.ToGo, Line(_menu.WaterPack, "R"));

        Assert.Equal((0m, 3.50m, 0m), (order.TaxableSubtotal, order.ExemptSubtotal, order.TaxTotal));
        Assert.Equal(2, order.Lines[1].Quantity);
    }

    [Fact]
    public void Component_line_ids_are_stable_uuid_v8_and_distinct()
    {
        var line = Guid.CreateVersion7();

        Assert.Equal(OrderCalculator.ComponentLineId(line, 0), OrderCalculator.ComponentLineId(line, 0));
        Assert.NotEqual(OrderCalculator.ComponentLineId(line, 0), OrderCalculator.ComponentLineId(line, 1));
        Assert.Equal(8, OrderCalculator.ComponentLineId(line, 3).Version);
    }

    [Fact]
    public void Modifier_deltas_count_per_option_quantity_and_multiply_with_the_line_quantity()
    {
        var order = Price(ConsumptionMode.DineIn, Line(_menu.Latte, "L", quantity: 3, modifiers: [new(_menu.OatMilk), new(_menu.ExtraShot, 2)]));

        var line = order.Lines.Single();
        Assert.Equal((5.95m, 3 * (5.95m + 0.75m + 1.80m)), (line.UnitPrice, line.LineTotal)); // 25.50
        Assert.Equal(2.26m, order.TaxTotal); // 25.50 × 0.08875 = 2.263125
    }

    [Fact]
    public void Line_discounts_by_amount_and_percent()
    {
        var order = Price(
            ConsumptionMode.DineIn,
            Line(_menu.Croissant, "R", discount: new Discount(DiscountType.Amount, 1.00m)),
            Line(_menu.Mug, "R", discount: new Discount(DiscountType.Percent, 25m)),
            Line(_menu.Croissant, "R", discount: new Discount(DiscountType.Amount, 50m)));

        Assert.Equal([2.75m, 9.00m, 0m], order.Lines.Select(l => l.LineTotal));
        Assert.Equal([1.00m, 3.00m, 3.75m], order.Lines.Select(l => l.LineDiscount));
        Assert.Equal((19.50m, 7.75m, 11.75m), (order.Subtotal, order.DiscountTotal, order.TaxableSubtotal));
    }

    [Fact]
    public void The_order_discount_is_spread_pro_rata_in_cents_with_the_remainder_on_the_largest_line()
    {
        var order = Price(
            ConsumptionMode.DineIn,
            new Discount(DiscountType.Amount, 1.00m),
            Line(_menu.Croissant, "R"), Line(_menu.Croissant, "R"), Line(_menu.Latte, "S"));

        // net 3.75, 3.75, 4.50 = 12.00 → shares 0.3125 → 0.31, 0.31, 0.375 → 0.38; remainder 0.00
        Assert.Equal([0.31m, 0.31m, 0.38m], order.Lines.Select(l => l.LineDiscount));
        Assert.Equal((1.00m, 11.00m, 0.98m, 11.98m), (order.DiscountTotal, order.TaxableSubtotal, order.TaxTotal, order.Total));
    }

    [Fact]
    public void Rounding_leftovers_of_the_order_discount_go_to_the_largest_line()
    {
        var order = Price(
            ConsumptionMode.DineIn,
            new Discount(DiscountType.Amount, 0.10m),
            Line(_menu.Croissant, "R"), Line(_menu.Croissant, "R"), Line(_menu.Croissant, "R"));

        // 0.0333 each → 0.03 × 3 = 0.09; the extra cent goes to the first largest line
        Assert.Equal([0.04m, 0.03m, 0.03m], order.Lines.Select(l => l.LineDiscount));
        Assert.Equal(0.10m, order.DiscountTotal);
    }

    [Fact]
    public void A_percent_order_discount_applies_after_line_discounts_and_never_goes_below_zero()
    {
        var percent = Price(ConsumptionMode.ToGo, new Discount(DiscountType.Percent, 10m),
            Line(_menu.Latte, "M", modifiers: [new(_menu.OatMilk)], discount: new Discount(DiscountType.Amount, 1.00m)), Line(_menu.BagelDozen, "12"));
        var huge = Price(ConsumptionMode.ToGo, new Discount(DiscountType.Amount, 500m), Line(_menu.Croissant, "R"));

        Assert.Equal([1.50m, 1.40m], percent.Lines.Select(l => l.LineDiscount)); // net 5.00 / 14.00, 10 % of 19.00 = 1.90 → 0.50 / 1.40
        Assert.Equal((4.50m, 12.60m, 0.40m, 17.50m), (percent.TaxableSubtotal, percent.ExemptSubtotal, percent.TaxTotal, percent.Total));
        Assert.Equal((0m, 3.75m, 0m), (huge.Total, huge.DiscountTotal, huge.Lines.Single().LineTotal));
    }

    [Theory]
    [InlineData(1.00, 0.0875, 0.09)]   // 0.0875 → half up
    [InlineData(2.00, 0.0875, 0.18)]   // 0.175
    [InlineData(6.00, 0.08875, 0.53)]  // 0.5325
    [InlineData(20.00, 0.08875, 1.78)] // 1.775
    [InlineData(0.00, 0.08875, 0.00)]
    public void Tax_is_rounded_half_up_to_the_cent(decimal taxable, decimal rate, decimal tax) =>
        Assert.Equal(tax, OrderCalculator.Tax(taxable, rate));

    [Fact]
    public void A_future_rate_applies_only_from_its_business_date()
    {
        var store = _menu.Store(new TaxRate(0.08875m, TestMenu.RateStart), new TaxRate(0.09m, Today.AddDays(1)));
        var input = Input(ConsumptionMode.DineIn, Line(_menu.Mug, "R"));

        var today = OrderCalculator.Price(input, _menu.Lookup, store, Today).Order!;
        var tomorrow = OrderCalculator.Price(input, _menu.Lookup, store, Today.AddDays(1)).Order!;

        Assert.Equal((0.08875m, 1.07m), (today.TaxRate, today.TaxTotal));
        Assert.Equal((0.09m, 1.08m), (tomorrow.TaxRate, tomorrow.TaxTotal));
    }

    [Fact]
    public void Before_the_first_rate_the_store_is_not_ready()
    {
        var result = OrderCalculator.Price(Input(ConsumptionMode.DineIn, Line(_menu.Mug, "R")), _menu.Lookup, _menu.Store(), new DateOnly(2025, 12, 31));

        Assert.Null(result.Order);
        Assert.NotNull(result.StoreProblem);
    }

    [Theory]
    [InlineData("06:00:00Z", "2026-12-07")] // 01:00 New York, before the 04:00 start
    [InlineData("08:59:00Z", "2026-12-07")] // 03:59 New York
    [InlineData("09:00:00Z", "2026-12-08")] // 04:00 New York
    [InlineData("23:30:00Z", "2026-12-08")] // 18:30 New York
    public void The_business_date_starts_at_the_stores_hour_in_its_time_zone(string utcTime, string expected)
    {
        var at = DateTimeOffset.Parse($"2026-12-08T{utcTime}", System.Globalization.CultureInfo.InvariantCulture);
        var date = OrderCalculator.BusinessDate(_menu.Store(), at);

        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), date);
    }

    [Fact]
    public void Unavailable_items_options_and_combo_components_are_listed_together()
    {
        var lookup = _menu.Lookup;
        lookup[_menu.BagelDozen.MenuItemId] = _menu.BagelDozen with { IsAvailable = false };
        var missing = Guid.CreateVersion7();

        var result = OrderCalculator.Price(
            Input(ConsumptionMode.ToGo,
                Line(_menu.SoldOut, "R"),
                Line(_menu.Latte, "M", modifiers: [new(_menu.Vanilla)]),
                Line(_menu.Combo, "R"),
                new PricingLine(Guid.CreateVersion7(), missing, "M", 1, null, null, null)),
            lookup, _menu.Store(), Today);

        Assert.Null(result.Order);
        Assert.Equal(
            [(_menu.SoldOut.MenuItemId, (Guid?)null), (_menu.Latte.MenuItemId, _menu.Vanilla), (_menu.BagelDozen.MenuItemId, null), (missing, null)],
            result.Unavailable.Select(u => (u.MenuItemId, u.OptionId)));
    }

    [Fact]
    public void Invalid_requests_are_400_with_a_field_per_problem()
    {
        var latte = Guid.CreateVersion7();
        var result = OrderCalculator.Price(
            Input(ConsumptionMode.ToGo,
                new PricingLine(latte, _menu.Latte.MenuItemId, "XL", 1, null, null, null),
                new PricingLine(Guid.CreateVersion7(), _menu.Latte.MenuItemId, "M", 0, [new(_menu.OatMilk), new(_menu.WholeMilk)], new string('x', 101), null),
                new PricingLine(Guid.CreateVersion7(), _menu.Latte.MenuItemId, "M", 1, [new(Guid.CreateVersion7()), new(_menu.ExtraShot, 11)], null, new Discount(DiscountType.Percent, 120m))),
            _menu.Lookup, _menu.Store(), Today);

        Assert.Null(result.Order);
        Assert.Equal(
            ["lines[0].sizeCode", "lines[1].modifiers", "lines[1].notes", "lines[1].quantity", "lines[2].discount", "lines[2].modifiers[0].optionId", "lines[2].modifiers[1].quantity"],
            result.Errors.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void An_order_needs_lines_with_their_own_ids()
    {
        var id = Guid.CreateVersion7();
        var empty = OrderCalculator.Price(new PricingInput(ConsumptionMode.ToGo, [], null), _menu.Lookup, _menu.Store(), Today);
        var twice = OrderCalculator.Price(
            Input(ConsumptionMode.ToGo, new PricingLine(id, _menu.Mug.MenuItemId, "R", 1, null, null, null), new PricingLine(id, _menu.Mug.MenuItemId, "R", 1, null, null, null)),
            _menu.Lookup, _menu.Store(), Today);

        Assert.Contains("lines", empty.Errors.Keys);
        Assert.Contains("lines", twice.Errors.Keys);
    }

    [Fact]
    public void A_single_size_item_may_omit_the_size()
    {
        var order = Price(ConsumptionMode.DineIn, new PricingLine(Guid.CreateVersion7(), _menu.Mug.MenuItemId, null, 1, null, null, null));

        Assert.Equal("R", order.Lines.Single().SizeCode);
    }

    private static PricingLine Line(MenuItemChanged item, string size, int quantity = 1, ModifierChoice[]? modifiers = null, Discount? discount = null) =>
        new(Guid.CreateVersion7(), item.MenuItemId, size, quantity, modifiers ?? [], null, discount);

    private static PricingInput Input(ConsumptionMode mode, params PricingLine[] lines) => new(mode, lines, null);

    private PricedOrder Price(ConsumptionMode mode, params PricingLine[] lines) => Price(mode, (Discount?)null, lines);

    private PricedOrder Price(ConsumptionMode mode, Discount? orderDiscount, params PricingLine[] lines)
    {
        var result = OrderCalculator.Price(new PricingInput(mode, lines, orderDiscount), _menu.Lookup, _menu.Store(), Today);
        Assert.True(result.Order is not null, $"{string.Join("; ", result.Errors.Select(e => $"{e.Key}: {string.Join(" ", e.Value)}"))} {result.StoreProblem}");
        return result.Order;
    }

    private PricedOrder Price(ConsumptionMode mode, IReadOnlyList<MenuItemChanged> items, params PricingLine[] lines)
    {
        var result = OrderCalculator.Price(new PricingInput(mode, lines, null), items.ToDictionary(i => i.MenuItemId), _menu.Store(), Today);
        return result.Order!;
    }
}

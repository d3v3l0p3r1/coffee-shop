using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>
/// Input rules of the menu admin API (T16). Each method returns field errors keyed by the JSON path of the field
/// (<c>sizes[1].price</c>), ready for a 400 validation problem. Rules that need the database (the category exists, a
/// combo part is not a combo) are checked by the endpoints and added to the same errors.
/// </summary>
internal static class MenuValidator
{
    public const int MaxNameLength = 60;
    public const int MaxDescriptionLength = 300;
    public const int MaxSizeCodeLength = 8;
    public const int MaxAllergenLength = 40;
    public const int MaxReasonLength = 200;
    public static readonly IReadOnlySet<string> Units = new HashSet<string>(StringComparer.Ordinal) { "g", "ml", "pcs" };

    public static Dictionary<string, string[]> Category(CategoryRequest body)
    {
        var errors = new Errors();
        errors.Name("name", body.Name);
        return errors.Result;
    }

    public static Dictionary<string, string[]> Item(ItemRequest body, out TaxCategory taxCategory, out Station station)
    {
        var errors = new Errors();
        errors.Name("name", body.Name);
        if (body.Description is { Length: > MaxDescriptionLength })
        {
            errors.Add("description", $"At most {MaxDescriptionLength} characters.");
        }

        if (body.CategoryId is null || body.CategoryId == Guid.Empty)
        {
            errors.Add("categoryId", "Required.");
        }

        taxCategory = default;
        if (!Enum.TryParse(body.TaxCategory, ignoreCase: false, out taxCategory) || !Enum.IsDefined(taxCategory) || int.TryParse(body.TaxCategory, out _))
        {
            errors.Add("taxCategory", $"Required, one of {string.Join(", ", Enum.GetNames<TaxCategory>())}.");
        }

        station = Station.Bar; // drinks are the default
        if (body.Station is not null && (!Enum.TryParse(body.Station, ignoreCase: false, out station) || !Enum.IsDefined(station) || int.TryParse(body.Station, out _)))
        {
            errors.Add("station", $"One of {string.Join(", ", Enum.GetNames<Station>())}.");
        }

        if (body.Calories is < 0)
        {
            errors.Add("calories", "Zero or more.");
        }

        errors.Allergens("allergens", body.Allergens);
        Sizes(errors, body.Sizes);

        if (body.ModifierGroupIds is { } groups && groups.Distinct().Count() != groups.Count)
        {
            errors.Add("modifierGroupIds", "Each group once.");
        }

        var components = body.ComboComponents ?? [];
        if (body.IsCombo == true && components.Count == 0)
        {
            errors.Add("comboComponents", "A combo needs at least one component.");
        }
        else if (body.IsCombo != true && components.Count > 0)
        {
            errors.Add("comboComponents", "Only a combo has components.");
        }

        for (var i = 0; i < components.Count; i++)
        {
            if (components[i].MenuItemId is null || components[i].MenuItemId == Guid.Empty)
            {
                errors.Add($"comboComponents[{i}].menuItemId", "Required.");
            }

            if (components[i].Quantity is not > 0)
            {
                errors.Add($"comboComponents[{i}].quantity", "At least 1.");
            }
        }

        if (components.Where(c => c.MenuItemId is not null).GroupBy(c => c.MenuItemId).Any(g => g.Count() > 1))
        {
            errors.Add("comboComponents", "Each component item once.");
        }

        return errors.Result;
    }

    public static Dictionary<string, string[]> ModifierGroup(ModifierGroupRequest body)
    {
        var errors = new Errors();
        errors.Name("name", body.Name);
        if (body.MinSelect is not >= 0)
        {
            errors.Add("minSelect", "Required, zero or more.");
        }

        if (body.MaxSelect is not >= 1)
        {
            errors.Add("maxSelect", "Required, at least 1.");
        }
        else if (body.MinSelect > body.MaxSelect)
        {
            errors.Add("minSelect", "At most maxSelect.");
        }

        var options = body.Options ?? [];
        if (options.Count == 0)
        {
            errors.Add("options", "At least one option.");
        }
        else if (body.MinSelect > options.Count)
        {
            errors.Add("minSelect", "At most the number of options.");
        }

        for (var i = 0; i < options.Count; i++)
        {
            errors.Name($"options[{i}].name", options[i].Name);
            if (options[i].PriceDelta is not >= 0)
            {
                errors.Add($"options[{i}].priceDelta", "Required, zero or more.");
            }

            errors.Allergens($"options[{i}].allergens", options[i].Allergens);
        }

        if (options.Where(o => o.Id is not null).GroupBy(o => o.Id).Any(g => g.Count() > 1))
        {
            errors.Add("options", "Each option id once.");
        }

        return errors.Result;
    }

    public static Dictionary<string, string[]> Availability(AvailabilityRequest body)
    {
        var errors = new Errors();
        if (body.IsAvailable is null)
        {
            errors.Add("isAvailable", "Required.");
        }

        if (body.Reason is { Length: > MaxReasonLength })
        {
            errors.Add("reason", $"At most {MaxReasonLength} characters.");
        }

        return errors.Result;
    }

    /// <summary>A recipe for an item with sizes <paramref name="sizeCodes"/> whose modifier groups have options <paramref name="optionIds"/>.</summary>
    public static Dictionary<string, string[]> Recipe(RecipeRequest body, IReadOnlySet<string> sizeCodes, IReadOnlySet<Guid> optionIds)
    {
        var errors = new Errors();
        var sizes = body.Sizes ?? [];
        for (var i = 0; i < sizes.Count; i++)
        {
            if (sizes[i].SizeCode is not { } code || !sizeCodes.Contains(code))
            {
                errors.Add($"sizes[{i}].sizeCode", $"One of the item's sizes: {string.Join(", ", sizeCodes)}.");
            }

            var lines = sizes[i].Ingredients ?? [];
            for (var j = 0; j < lines.Count; j++)
            {
                var path = $"sizes[{i}].ingredients[{j}]";
                if (lines[j].IngredientId is null || lines[j].IngredientId == Guid.Empty)
                {
                    errors.Add($"{path}.ingredientId", "Required.");
                }

                if (lines[j].Quantity is not > 0)
                {
                    errors.Add($"{path}.quantity", "Required, more than zero.");
                }

                if (lines[j].Unit is not { } unit || !Units.Contains(unit))
                {
                    errors.Add($"{path}.unit", "One of g, ml, pcs.");
                }
            }

            if (lines.Where(l => l.IngredientId is not null).GroupBy(l => l.IngredientId).Any(g => g.Count() > 1))
            {
                errors.Add($"sizes[{i}].ingredients", "Each ingredient once per size.");
            }
        }

        if (sizes.Where(s => s.SizeCode is not null).GroupBy(s => s.SizeCode).Any(g => g.Count() > 1))
        {
            errors.Add("sizes", "Each size once.");
        }

        var effects = body.ModifierEffects ?? [];
        for (var i = 0; i < effects.Count; i++)
        {
            var path = $"modifierEffects[{i}]";
            if (effects[i].OptionId is not { } option || !optionIds.Contains(option))
            {
                errors.Add($"{path}.optionId", "An option of one of the item's modifier groups.");
            }

            if (effects[i].IngredientId is null || effects[i].IngredientId == Guid.Empty)
            {
                errors.Add($"{path}.ingredientId", "Required.");
            }

            if (effects[i].QuantityDelta is null || (effects[i].QuantityDelta == 0 && effects[i].ReplacesIngredientId is null))
            {
                errors.Add($"{path}.quantityDelta", "Required; zero only when the option replaces an ingredient.");
            }
        }

        if (effects.Where(e => e.OptionId is not null && e.IngredientId is not null).GroupBy(e => (e.OptionId, e.IngredientId)).Any(g => g.Count() > 1))
        {
            errors.Add("modifierEffects", "Each ingredient once per option.");
        }

        return errors.Result;
    }

    private static void Sizes(Errors errors, IReadOnlyList<SizeRequest>? sizes)
    {
        if (sizes is not { Count: > 0 })
        {
            errors.Add("sizes", "At least one size.");
            return;
        }

        for (var i = 0; i < sizes.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(sizes[i].SizeCode) || sizes[i].SizeCode!.Trim().Length > MaxSizeCodeLength)
            {
                errors.Add($"sizes[{i}].sizeCode", $"Required, at most {MaxSizeCodeLength} characters.");
            }

            errors.Name($"sizes[{i}].name", sizes[i].Name);
            if (sizes[i].Price is not >= 0)
            {
                errors.Add($"sizes[{i}].price", "Required, zero or more.");
            }
        }

        if (sizes.Where(s => s.SizeCode is not null).GroupBy(s => s.SizeCode!.Trim(), StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            errors.Add("sizes", "Each size code once.");
        }
    }

    private sealed class Errors
    {
        public Dictionary<string, string[]> Result { get; } = [];

        public void Add(string field, string message) =>
            Result[field] = Result.TryGetValue(field, out var existing) ? [.. existing, message] : [message];

        public void Name(string field, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Trim().Length > MaxNameLength)
            {
                Add(field, $"Required, at most {MaxNameLength} characters.");
            }
        }

        public void Allergens(string field, IReadOnlyList<string>? allergens)
        {
            if (allergens is not null && allergens.Any(a => string.IsNullOrWhiteSpace(a) || a.Trim().Length > MaxAllergenLength))
            {
                Add(field, $"Each allergen 1 to {MaxAllergenLength} characters.");
            }
        }
    }
}

using CoffeeShop.Admin.Api;
using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Ordering.Contracts;

namespace CoffeeShop.Admin.Forms;

/// <summary>One size row of the item editor.</summary>
public sealed class SizeRow
{
    public string SizeCode { get; set; } = "";

    public string Name { get; set; } = "";

    public decimal? Price { get; set; }
}

/// <summary>
/// The item editor's model (T22). <see cref="Validate"/> mirrors the server's rules (Catalog <c>MenuValidator</c>) so
/// most mistakes show before saving; the server's answer is mapped onto the same field keys.
/// </summary>
public sealed class ItemForm
{
    public const int MaxNameLength = 60;
    public const int MaxDescriptionLength = 300;
    public const int MaxSizeCodeLength = 8;
    public const int MaxAllergenLength = 40;

    /// <summary>The allergens the editor offers (US major nine plus gluten); others can be typed.</summary>
    public static IReadOnlyList<string> CommonAllergens { get; } = ["milk", "eggs", "fish", "shellfish", "tree nuts", "peanuts", "wheat", "gluten", "soy", "sesame"];

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public bool IsNew { get; set; } = true;

    public Guid? CategoryId { get; set; }

    public string Name { get; set; } = "";

    public string? Description { get; set; }

    public TaxCategory TaxCategory { get; set; } = TaxCategory.PreparedFoodAndDrink;

    public Station Station { get; set; } = Station.Bar;

    public int? Calories { get; set; }

    public List<string> Allergens { get; set; } = [];

    public List<SizeRow> Sizes { get; set; } = [new() { SizeCode = "R", Name = "Regular" }];

    public List<Guid> ModifierGroupIds { get; set; } = [];

    /// <summary>Combos keep their components (edited through the API for now).</summary>
    public bool IsCombo { get; set; }

    public List<MenuComboComponentDto> ComboComponents { get; set; } = [];

    public static ItemForm From(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return new()
        {
            Id = item.Id,
            IsNew = false,
            CategoryId = item.CategoryId,
            Name = item.Name,
            Description = item.Description,
            TaxCategory = item.TaxCategory,
            Station = item.Station,
            Calories = item.Calories,
            Allergens = [.. item.Allergens],
            Sizes = [.. item.Sizes.Select(s => new SizeRow { SizeCode = s.SizeCode, Name = s.Name, Price = s.Price })],
            ModifierGroupIds = [.. item.ModifierGroupIds],
            IsCombo = item.IsCombo,
            ComboComponents = [.. item.ComboComponents],
        };
    }

    public ItemRequest ToRequest() => new(
        IsNew ? Id : null,
        CategoryId ?? Guid.Empty,
        Name.Trim(),
        string.IsNullOrWhiteSpace(Description) ? null : Description.Trim(),
        TaxCategory,
        Station,
        IsCombo,
        Calories,
        [.. Allergens.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)],
        [.. Sizes.Select(s => new SizeRequest(s.SizeCode.Trim(), s.Name.Trim(), s.Price ?? -1))],
        [.. ModifierGroupIds],
        [.. ComboComponents]);

    /// <summary>A comparable snapshot, for the unsaved-changes warning.</summary>
    public string Fingerprint() => System.Text.Json.JsonSerializer.Serialize(ToRequest() with { Id = null });

    /// <summary>The server's rules, checked in the browser: name, description, category, calories, allergens, sizes.</summary>
    public FormErrors Validate()
    {
        var errors = new FormErrors();
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > MaxNameLength)
        {
            errors.Add("name", $"Required, at most {MaxNameLength} characters.");
        }

        if (Description is { Length: > MaxDescriptionLength })
        {
            errors.Add("description", $"At most {MaxDescriptionLength} characters.");
        }

        if (CategoryId is null || CategoryId == Guid.Empty)
        {
            errors.Add("categoryId", "Required.");
        }

        if (Calories is < 0)
        {
            errors.Add("calories", "Zero or more.");
        }

        if (Allergens.Any(a => string.IsNullOrWhiteSpace(a) || a.Trim().Length > MaxAllergenLength))
        {
            errors.Add("allergens", $"Each allergen 1 to {MaxAllergenLength} characters.");
        }

        if (Sizes.Count == 0)
        {
            errors.Add("sizes", "At least one size.");
        }

        for (var i = 0; i < Sizes.Count; i++)
        {
            var size = Sizes[i];
            if (string.IsNullOrWhiteSpace(size.SizeCode) || size.SizeCode.Trim().Length > MaxSizeCodeLength)
            {
                errors.Add($"sizes[{i}].sizeCode", $"Required, at most {MaxSizeCodeLength} characters.");
            }

            if (string.IsNullOrWhiteSpace(size.Name) || size.Name.Trim().Length > MaxNameLength)
            {
                errors.Add($"sizes[{i}].name", $"Required, at most {MaxNameLength} characters.");
            }

            if (size.Price is not >= 0)
            {
                errors.Add($"sizes[{i}].price", "Required, zero or more.");
            }
        }

        if (Sizes.Where(s => !string.IsNullOrWhiteSpace(s.SizeCode)).GroupBy(s => s.SizeCode.Trim(), StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            errors.Add("sizes", "Each size code once.");
        }

        return errors;
    }
}

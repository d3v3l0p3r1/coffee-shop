using CoffeeShop.Admin.Api;

namespace CoffeeShop.Admin.Forms;

public sealed class OptionRow
{
    public Guid? Id { get; set; }

    public string Name { get; set; } = "";

    public decimal? PriceDelta { get; set; } = 0m;

    public string Allergens { get; set; } = "";

    public bool IsAvailable { get; set; } = true;
}

/// <summary>The modifier group editor's model; <see cref="Validate"/> mirrors the server's rules.</summary>
public sealed class ModifierGroupForm
{
    public Guid? Id { get; set; }

    public string Name { get; set; } = "";

    public int MinSelect { get; set; }

    public int MaxSelect { get; set; } = 1;

    public List<OptionRow> Options { get; set; } = [new()];

    public static ModifierGroupForm From(ModifierGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return new()
        {
            Id = group.Id,
            Name = group.Name,
            MinSelect = group.MinSelect,
            MaxSelect = group.MaxSelect,
            Options = [.. group.Options.Select(o => new OptionRow { Id = o.Id, Name = o.Name, PriceDelta = o.PriceDelta, Allergens = string.Join(", ", o.Allergens), IsAvailable = o.IsAvailable })],
        };
    }

    public ModifierGroupRequest ToRequest() => new(
        Id ?? Guid.CreateVersion7(), Name.Trim(), MinSelect, MaxSelect,
        [.. Options.Select(o => new ModifierOptionRequest(o.Id, o.Name.Trim(), o.PriceDelta ?? -1, Split(o.Allergens), o.IsAvailable))]);

    public FormErrors Validate()
    {
        var errors = new FormErrors();
        if (string.IsNullOrWhiteSpace(Name) || Name.Trim().Length > ItemForm.MaxNameLength)
        {
            errors.Add("name", $"Required, at most {ItemForm.MaxNameLength} characters.");
        }

        if (MinSelect < 0)
        {
            errors.Add("minSelect", "Required, zero or more.");
        }

        if (MaxSelect < 1)
        {
            errors.Add("maxSelect", "Required, at least 1.");
        }
        else if (MinSelect > MaxSelect)
        {
            errors.Add("minSelect", "At most the maximum.");
        }

        if (Options.Count == 0)
        {
            errors.Add("options", "At least one option.");
        }
        else if (MinSelect > Options.Count)
        {
            errors.Add("minSelect", "At most the number of options.");
        }

        for (var i = 0; i < Options.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Options[i].Name) || Options[i].Name.Trim().Length > ItemForm.MaxNameLength)
            {
                errors.Add($"options[{i}].name", $"Required, at most {ItemForm.MaxNameLength} characters.");
            }

            if (Options[i].PriceDelta is not >= 0)
            {
                errors.Add($"options[{i}].priceDelta", "Required, zero or more.");
            }
        }

        return errors;
    }

    private static List<string> Split(string allergens) =>
        [.. allergens.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(a => a.ToLowerInvariant()).Distinct()];
}

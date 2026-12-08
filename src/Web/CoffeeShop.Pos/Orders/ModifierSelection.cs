using CoffeeShop.Catalog.Contracts;

namespace CoffeeShop.Pos.Orders;

/// <summary>
/// The choices for one item before it goes into the cart: size, options per modifier group, quantity, note. Checks
/// each group's min/max for the cashier (the server checks again when it prices the order).
/// </summary>
public sealed class ModifierSelection
{
    private readonly Dictionary<Guid, List<Guid>> _selected = [];

    public ModifierSelection(MenuEntryDto item, IReadOnlyDictionary<Guid, MenuModifierGroupDto> groups)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(groups);
        Item = item;
        Groups = [.. item.ModifierGroupIds.Where(groups.ContainsKey).Select(id => groups[id])];
        SizeCode = item.Sizes.Count > 0 ? item.Sizes[0].SizeCode : null;
        foreach (var group in Groups)
        {
            _selected[group.Id] = [];
        }
    }

    public MenuEntryDto Item { get; }

    public IReadOnlyList<MenuModifierGroupDto> Groups { get; }

    public string? SizeCode { get; set; }

    public int Quantity { get; private set; } = 1;

    public string? Notes { get; set; }

    public MenuSizeDto? Size => Item.Sizes.FirstOrDefault(s => s.SizeCode == SizeCode);

    public bool IsSelected(Guid groupId, Guid optionId) => _selected.TryGetValue(groupId, out var list) && list.Contains(optionId);

    public int Count(Guid groupId) => _selected.TryGetValue(groupId, out var list) ? list.Count : 0;

    /// <summary>
    /// Selects or clears an option. A choose-one group (max 1) switches to the tapped option; a full group ignores the
    /// tap. Returns false when nothing changed (sold out, unknown, or the group is full).
    /// </summary>
    public bool Toggle(Guid groupId, Guid optionId)
    {
        var group = Groups.FirstOrDefault(g => g.Id == groupId);
        var option = group?.Options.FirstOrDefault(o => o.Id == optionId);
        if (group is null || option is null)
        {
            return false;
        }

        var list = _selected[groupId];
        if (list.Remove(optionId))
        {
            return true;
        }

        if (!option.IsAvailable)
        {
            return false;
        }

        if (group.MaxSelect == 1)
        {
            list.Clear();
        }
        else if (group.MaxSelect > 0 && list.Count >= group.MaxSelect)
        {
            return false;
        }

        list.Add(optionId);
        return true;
    }

    public void ChangeQuantity(int delta) => Quantity = Math.Clamp(Quantity + delta, 1, 99);

    /// <summary>What is still missing, per group: "Choose 1 Milk".</summary>
    public IReadOnlyList<string> Problems =>
    [
        .. Item.Sizes.Count > 0 && Size is null ? ["Choose a size"] : Array.Empty<string>(),
        .. Groups.Where(g => Count(g.Id) < g.MinSelect).Select(g => $"Choose {(g.MinSelect == 1 ? "1" : $"at least {g.MinSelect}")} {g.Name}"),
    ];

    public bool IsValid => Item.IsAvailable && Problems.Count == 0;

    /// <summary>The item's allergens and those of the selected options, sorted.</summary>
    public IReadOnlyList<string> Allergens =>
    [
        .. Item.Allergens.Concat(SelectedOptions.SelectMany(o => o.Allergens)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase),
    ];

    public IEnumerable<MenuModifierOptionDto> SelectedOptions =>
        Groups.SelectMany(g => g.Options.Where(o => IsSelected(g.Id, o.Id)));

    /// <summary>The cart line for these choices (a new line id each time).</summary>
    public CartLine ToLine() => new(
        Guid.CreateVersion7(), Item.Id, Item.Name, SizeCode, Size?.Name, Quantity,
        [.. SelectedOptions.Select(o => new CartOption(o.Id, o.Name))], string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim());
}

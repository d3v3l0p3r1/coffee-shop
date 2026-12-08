using System.Security.Cryptography;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>Builds the menu document of the current store (store filter) and the image URLs.</summary>
internal static class MenuReader
{
    public const string ImagesPath = $"/api/{CatalogModule.Name}/images";

    public static async Task<MenuDto> BuildAsync(CatalogDbContext db, CancellationToken ct)
    {
        var categories = await db.Categories.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(ct);
        var categoryIds = categories.Select(c => c.Id).ToList();
        var items = await db.MenuItems.AsNoTracking().AsSplitQuery()
            .Include(i => i.Sizes).Include(i => i.ModifierGroups).Include(i => i.ComboComponents)
            .Where(i => !i.IsDeleted && categoryIds.Contains(i.CategoryId))
            .OrderBy(i => i.Name).ThenBy(i => i.Id)
            .ToListAsync(ct);
        var groupIds = items.SelectMany(i => i.ModifierGroups).Select(g => g.GroupId).Distinct().ToList();
        var groups = await db.ModifierGroups.AsNoTracking().Include(g => g.Options)
            .Where(g => groupIds.Contains(g.Id))
            .OrderBy(g => g.Name).ThenBy(g => g.Id)
            .ToListAsync(ct);

        var byCategory = items.ToLookup(i => i.CategoryId);
        IReadOnlyList<MenuCategoryDto> menuCategories =
        [
            .. categories.Select(c => new MenuCategoryDto(c.Id, c.Name, c.SortOrder, [.. byCategory[c.Id].Select(ToEntry)])),
        ];
        IReadOnlyList<MenuModifierGroupDto> menuGroups =
        [
            .. groups.Select(g => new MenuModifierGroupDto(g.Id, g.Name, g.MinSelect, g.MaxSelect,
                [.. g.Options.OrderBy(o => o.SortOrder).Select(o => new MenuModifierOptionDto(o.Id, o.Name, o.PriceDelta, o.Allergens, o.IsAvailable))])),
        ];

        // The ETag is a hash of the content: it changes with every visible change, and only then.
        var content = JsonSerializer.SerializeToUtf8Bytes(new { menuCategories, menuGroups }, JsonSerializerOptions.Web);
        var etag = $"\"{Convert.ToHexStringLower(SHA256.HashData(content))[..32]}\"";
        return new MenuDto(etag, menuCategories, menuGroups);
    }

    public static MenuEntryDto ToEntry(MenuItem i) => new(
        i.Id,
        i.Name,
        i.Description,
        i.TaxCategory,
        i.Station,
        i.IsCombo,
        [.. i.ComboComponents.OrderBy(c => c.ComponentItemId).Select(c => new MenuComboComponentDto(c.ComponentItemId, c.SizeCode, c.Quantity))],
        [.. i.Sizes.OrderBy(s => s.SortOrder).Select(s => new MenuSizeDto(s.SizeCode, s.Name, s.Price))],
        [.. i.ModifierGroups.OrderBy(g => g.SortOrder).Select(g => g.GroupId)],
        i.Allergens,
        i.Calories,
        Image(i.ImagePath),
        i.IsAvailable,
        i.AvailabilityReason?.ToString(),
        i.Version);

    public static MenuImageDto? Image(string? path) =>
        path is null ? null : new MenuImageDto($"{ImagesPath}/{path}.webp", $"{ImagesPath}/{path}-200.webp");
}

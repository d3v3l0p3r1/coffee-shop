using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>Category and modifier group admin API (T16). A change republishes every item that shows it.</summary>
internal static class MenuSetupEndpoints
{
    public static void MapMenuSetup(this IEndpointRouteBuilder app)
    {
        var categories = app.MapGroup($"{MenuEndpoints.Admin}/categories").WithTags(CatalogModule.Name).RequireAuthorization(CoffeeShopPolicies.Manager);
        categories.MapGet("/", ListCategories);
        categories.MapPost("/", CreateCategory);
        categories.MapPut("/{id:guid}", UpdateCategory);
        categories.MapDelete("/{id:guid}", DeleteCategory);

        var groups = app.MapGroup($"{MenuEndpoints.Admin}/modifier-groups").WithTags(CatalogModule.Name).RequireAuthorization(CoffeeShopPolicies.Manager);
        groups.MapGet("/", ListGroups);
        groups.MapGet("/{id:guid}", GetGroup);
        groups.MapPost("/", CreateGroup);
        groups.MapPut("/{id:guid}", UpdateGroup);
        groups.MapDelete("/{id:guid}", DeleteGroup);
    }

    private static async Task<IResult> ListCategories(CatalogDbContext db, ICurrentStore store, CancellationToken ct) =>
        store.StoreId is null
            ? MenuEndpoints.NoStore()
            : TypedResults.Ok(await db.Categories.AsNoTracking()
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new CategoryResponse(c.Id, c.Name, c.SortOrder, c.IsActive))
                .ToListAsync(ct));

    private static async Task<IResult> CreateCategory(CategoryRequest body, CatalogDbContext db, ICurrentStore store, MenuPublisher publisher, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return MenuEndpoints.NoStore();
        }

        var id = body.Id ?? Guid.CreateVersion7();
        if (await db.Categories.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) is { } existing)
        {
            return existing.StoreId == storeId ? TypedResults.Ok(CategoryResponse.From(existing)) : TypedResults.Conflict();
        }

        var errors = MenuValidator.Category(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var category = new Category { Id = id, StoreId = storeId, Name = body.Name!.Trim(), SortOrder = body.SortOrder ?? 0, IsActive = body.IsActive ?? true };
        await using var transaction = await publisher.BeginAsync(ct);
        db.Categories.Add(category);
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Created($"{MenuEndpoints.Admin}/categories/{id}", CategoryResponse.From(category));
    }

    private static async Task<IResult> UpdateCategory(Guid id, CategoryRequest body, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == id, ct) is not { } category)
        {
            return TypedResults.NotFound();
        }

        var errors = MenuValidator.Category(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var renamed = category.Name != body.Name!.Trim();
        await using var transaction = await publisher.BeginAsync(ct);
        category.Name = body.Name.Trim();
        category.SortOrder = body.SortOrder ?? category.SortOrder;
        category.IsActive = body.IsActive ?? category.IsActive;
        await db.SaveChangesAsync(ct);
        if (renamed)
        {
            // MenuItemChanged carries the category name.
            await publisher.ItemsChangedAsync(await db.MenuItems.Where(i => i.CategoryId == id && !i.IsDeleted).Select(i => i.Id).ToListAsync(ct), ct);
        }

        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Ok(CategoryResponse.From(category));
    }

    /// <summary>Deactivates the category; only possible while no live item is in it.</summary>
    private static async Task<IResult> DeleteCategory(Guid id, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        if (await db.Categories.SingleOrDefaultAsync(c => c.Id == id, ct) is not { } category)
        {
            return TypedResults.NotFound();
        }

        if (await db.MenuItems.AnyAsync(i => i.CategoryId == id && !i.IsDeleted, ct))
        {
            return TypedResults.Problem("The category still has items; move or delete them first.", statusCode: StatusCodes.Status409Conflict);
        }

        await using var transaction = await publisher.BeginAsync(ct);
        category.IsActive = false;
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ListGroups(CatalogDbContext db, ICurrentStore store, CancellationToken ct) =>
        store.StoreId is null
            ? MenuEndpoints.NoStore()
            : TypedResults.Ok((await db.ModifierGroups.AsNoTracking().Include(g => g.Options).OrderBy(g => g.Name).ThenBy(g => g.Id).ToListAsync(ct))
                .Select(ModifierGroupResponse.From).ToList());

    private static async Task<IResult> GetGroup(Guid id, CatalogDbContext db, CancellationToken ct) =>
        await db.ModifierGroups.AsNoTracking().Include(g => g.Options).SingleOrDefaultAsync(g => g.Id == id, ct) is { } group
            ? TypedResults.Ok(ModifierGroupResponse.From(group))
            : TypedResults.NotFound();

    private static async Task<IResult> CreateGroup(ModifierGroupRequest body, CatalogDbContext db, ICurrentStore store, MenuPublisher publisher, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return MenuEndpoints.NoStore();
        }

        var id = body.Id ?? Guid.CreateVersion7();
        if (await db.ModifierGroups.IgnoreQueryFilters().AsNoTracking().Include(g => g.Options).SingleOrDefaultAsync(g => g.Id == id, ct) is { } existing)
        {
            return existing.StoreId == storeId ? TypedResults.Ok(ModifierGroupResponse.From(existing)) : TypedResults.Conflict();
        }

        var errors = MenuValidator.ModifierGroup(body);
        if (body.Options?.Select(o => o.Id).OfType<Guid>().ToList() is { Count: > 0 } optionIds
            && await db.ModifierOptions.AnyAsync(o => optionIds.Contains(o.Id), ct))
        {
            errors.TryAdd("options", ["An option id is already in use."]);
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var group = new ModifierGroup { Id = id, StoreId = storeId, Name = body.Name!.Trim() };
        Apply(group, body);
        await using var transaction = await publisher.BeginAsync(ct);
        db.ModifierGroups.Add(group);
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Created($"{MenuEndpoints.Admin}/modifier-groups/{id}", ModifierGroupResponse.From(group));
    }

    private static async Task<IResult> UpdateGroup(Guid id, ModifierGroupRequest body, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        if (await db.ModifierGroups.Include(g => g.Options).ThenInclude(o => o.Effects).SingleOrDefaultAsync(g => g.Id == id, ct) is not { } group)
        {
            return TypedResults.NotFound();
        }

        var errors = MenuValidator.ModifierGroup(body);
        var ownOptions = group.Options.Select(o => o.Id).ToHashSet();
        var foreignIds = body.Options?.Select(o => o.Id).OfType<Guid>().Where(o => !ownOptions.Contains(o)).ToList() ?? [];
        if (foreignIds.Count > 0)
        {
            errors.TryAdd("options", ["An option id belongs to another group; leave the id out for a new option."]);
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await publisher.BeginAsync(ct);
        var withEffects = group.Options.Where(o => o.Effects.Count > 0).Select(o => o.Id).ToList();
        Apply(group, body);
        await db.SaveChangesAsync(ct);
        var items = await ItemsUsingAsync(db, id, ct);
        await publisher.ItemsChangedAsync(items, ct);
        if (withEffects.Any(o => group.Options.All(x => x.Id != o)))
        {
            // A removed option took its recipe effects with it.
            await publisher.RecipesChangedAsync(items, ct);
        }

        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Ok(ModifierGroupResponse.From(group));
    }

    /// <summary>Removes the group from every item that uses it, then deletes it with its options and their recipe effects.</summary>
    private static async Task<IResult> DeleteGroup(Guid id, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        if (await db.ModifierGroups.Include(g => g.Options).ThenInclude(o => o.Effects).SingleOrDefaultAsync(g => g.Id == id, ct) is not { } group)
        {
            return TypedResults.NotFound();
        }

        var items = await ItemsUsingAsync(db, id, ct);
        var hadEffects = group.Options.Any(o => o.Effects.Count > 0);
        await using var transaction = await publisher.BeginAsync(ct);
        db.ModifierGroups.Remove(group);
        await db.SaveChangesAsync(ct);
        await publisher.ItemsChangedAsync(items, ct);
        if (hadEffects)
        {
            await publisher.RecipesChangedAsync(items, ct);
        }

        await publisher.CommitAsync(transaction, ct);
        return TypedResults.NoContent();
    }

    private static Task<List<Guid>> ItemsUsingAsync(CatalogDbContext db, Guid groupId, CancellationToken ct) =>
        db.MenuItems.Where(i => !i.IsDeleted && i.ModifierGroups.Any(g => g.GroupId == groupId)).Select(i => i.Id).ToListAsync(ct);

    private static void Apply(ModifierGroup group, ModifierGroupRequest body)
    {
        group.Name = body.Name!.Trim();
        group.MinSelect = body.MinSelect!.Value;
        group.MaxSelect = body.MaxSelect!.Value;
        var wanted = body.Options!.Select((o, i) => new ModifierOption
        {
            Id = o.Id ?? Guid.CreateVersion7(),
            GroupId = group.Id,
            Name = o.Name!.Trim(),
            PriceDelta = o.PriceDelta!.Value,
            Allergens = MenuEndpoints.Allergens(o.Allergens),
            IsAvailable = o.IsAvailable ?? true,
            SortOrder = i,
        });
        Collections.Sync(group.Options, wanted, o => o.Id, (current, next) =>
        {
            (current.Name, current.PriceDelta, current.IsAvailable, current.SortOrder) = (next.Name, next.PriceDelta, next.IsAvailable, next.SortOrder);
            if (!current.Allergens.SequenceEqual(next.Allergens, StringComparer.Ordinal))
            {
                current.Allergens = next.Allergens;
            }
        });
    }
}

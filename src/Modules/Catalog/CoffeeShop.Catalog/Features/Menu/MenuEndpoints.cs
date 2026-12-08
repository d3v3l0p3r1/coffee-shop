using CoffeeShop.Catalog.Contracts;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging;
using CoffeeShop.Ordering.Contracts;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace CoffeeShop.Catalog.Features.Menu;

/// <summary>The menu read API and the item admin API (T16). Categories and modifier groups: <see cref="MenuSetupEndpoints"/>.</summary>
internal static class MenuEndpoints
{
    public const string Admin = $"/api/{CatalogModule.Name}/admin";

    public static void MapMenu(this IEndpointRouteBuilder app)
    {
        app.MapGet($"/api/{CatalogModule.Name}/menu", GetMenu).RequireAuthorization(CoffeeShopPolicies.DeviceOrManager).WithTags(CatalogModule.Name);

        var items = app.MapGroup($"{Admin}/items").WithTags(CatalogModule.Name);
        items.MapGet("/", List).RequireAuthorization(CoffeeShopPolicies.Manager);
        items.MapGet("/{id:guid}", Get).RequireAuthorization(CoffeeShopPolicies.Manager);
        items.MapPost("/", Create).RequireAuthorization(CoffeeShopPolicies.Manager);
        items.MapPut("/{id:guid}", Update).RequireAuthorization(CoffeeShopPolicies.Manager);
        items.MapDelete("/{id:guid}", Delete).RequireAuthorization(CoffeeShopPolicies.Manager);
        items.MapPatch("/{id:guid}/availability", SetAvailability).RequireAuthorization(CoffeeShopPolicies.Cashier);
        items.MapPut("/{id:guid}/recipe", SetRecipe).RequireAuthorization(CoffeeShopPolicies.Manager);
    }

    private static async Task<IResult> GetMenu(HttpContext http, ICatalogQueries catalog, ICurrentStore store, CancellationToken ct)
    {
        if (store.StoreId is null)
        {
            return NoStore();
        }

        var menu = await catalog.GetMenuAsync(ct);
        http.Response.Headers.ETag = menu.ETag;
        http.Response.Headers.CacheControl = "private, no-cache";
        return http.Request.Headers.IfNoneMatch.Any(v => v == menu.ETag || v == "*")
            ? TypedResults.StatusCode(StatusCodes.Status304NotModified)
            : TypedResults.Ok(menu);
    }

    private static async Task<IResult> List(CatalogDbContext db, ICurrentStore store, Guid? categoryId, bool? includeDeleted, CancellationToken ct)
    {
        if (store.StoreId is null)
        {
            return NoStore();
        }

        var items = await Items(db)
            .Where(i => (categoryId == null || i.CategoryId == categoryId) && (includeDeleted == true || !i.IsDeleted))
            .OrderBy(i => i.Name).ThenBy(i => i.Id)
            .ToListAsync(ct);
        var effects = await EffectsAsync(db, items, ct);
        return TypedResults.Ok(items.Select(i => ToResponse(i, effects)).ToList());
    }

    private static async Task<IResult> Get(Guid id, CatalogDbContext db, CancellationToken ct) =>
        await ResponseAsync(db, id, ct) is { } item ? TypedResults.Ok(item) : TypedResults.NotFound();

    private static async Task<IResult> Create(ItemRequest body, CatalogDbContext db, ICurrentStore store, MenuPublisher publisher, CancellationToken ct)
    {
        if (store.StoreId is not { } storeId)
        {
            return NoStore();
        }

        var id = body.Id ?? Guid.CreateVersion7();
        if (await db.MenuItems.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(i => i.Id == id, ct) is { } existing)
        {
            // Repeated create with the same client id: the current item, not a duplicate.
            return existing.StoreId == storeId ? TypedResults.Ok(await ResponseAsync(db, id, ct)) : TypedResults.Conflict();
        }

        var errors = MenuValidator.Item(body, out var taxCategory, out var station);
        await CheckReferencesAsync(db, body, id, errors, ct);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await publisher.BeginAsync(ct);
        var item = new MenuItem { Id = id, StoreId = storeId, Name = body.Name!.Trim() };
        Apply(item, body, taxCategory, station);
        db.MenuItems.Add(item);
        await db.SaveChangesAsync(ct);
        await publisher.ItemsChangedAsync([id], ct);
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Created($"{Admin}/items/{id}", await ResponseAsync(db, id, ct));
    }

    private static async Task<IResult> Update(Guid id, ItemRequest body, CatalogDbContext db, IEventPublisher events, MenuPublisher publisher, CancellationToken ct)
    {
        var item = await Items(db, tracked: true).SingleOrDefaultAsync(i => i.Id == id && !i.IsDeleted, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        var errors = MenuValidator.Item(body, out var taxCategory, out var station);
        await CheckReferencesAsync(db, body, id, errors, ct);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var oldPrices = item.Sizes.ToDictionary(s => s.SizeCode, s => s.Price, StringComparer.Ordinal);
        await using var transaction = await publisher.BeginAsync(ct);
        Apply(item, body, taxCategory, station);
        var sizeCodes = item.Sizes.Select(s => s.SizeCode).ToHashSet(StringComparer.Ordinal);
        var recipeChanged = item.RecipeLines.RemoveAll(l => !sizeCodes.Contains(l.SizeCode)) > 0;
        await db.SaveChangesAsync(ct);

        var version = (await publisher.ItemsChangedAsync([id], ct))[id];
        foreach (var size in item.Sizes.Where(s => oldPrices.TryGetValue(s.SizeCode, out var old) && old != s.Price))
        {
            events.Publish(id.ToString(), new PriceChanged(id, size.SizeCode, oldPrices[size.SizeCode], size.Price, version) { StoreId = item.StoreId });
        }

        if (recipeChanged)
        {
            await publisher.RecipesChangedAsync([id], ct);
        }

        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Ok(await ResponseAsync(db, id, ct));
    }

    private static async Task<IResult> Delete(Guid id, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        var item = await db.MenuItems.SingleOrDefaultAsync(i => i.Id == id, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        if (item.IsDeleted)
        {
            return TypedResults.NoContent();
        }

        var combos = await db.MenuItems.AsNoTracking()
            .Where(c => !c.IsDeleted && c.ComboComponents.Any(p => p.ComponentItemId == id))
            .Select(c => c.Name)
            .ToListAsync(ct);
        if (combos.Count > 0)
        {
            return TypedResults.Problem($"The item is part of the combos {string.Join(", ", combos)}; remove it there first.", statusCode: StatusCodes.Status409Conflict);
        }

        await using var transaction = await publisher.BeginAsync(ct);
        item.IsDeleted = true;
        await db.SaveChangesAsync(ct);
        await publisher.ItemsChangedAsync([id], ct);
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> SetAvailability(
        Guid id, AvailabilityRequest body, CatalogDbContext db, IEventPublisher events, MenuPublisher publisher, CancellationToken ct)
    {
        var errors = MenuValidator.Availability(body);
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        var item = await db.MenuItems.SingleOrDefaultAsync(i => i.Id == id && !i.IsDeleted, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        if (item.IsAvailable == body.IsAvailable)
        {
            return TypedResults.NoContent(); // already so: no change, no events
        }

        await using var transaction = await publisher.BeginAsync(ct);
        item.IsAvailable = body.IsAvailable!.Value;
        item.AvailabilityReason = AvailabilityReason.Manual;
        item.AvailabilityNote = string.IsNullOrWhiteSpace(body.Reason) ? null : body.Reason.Trim();
        await db.SaveChangesAsync(ct);
        var version = (await publisher.ItemsChangedAsync([id], ct))[id];
        events.Publish(id.ToString(), new MenuItemAvailabilityChanged(id, item.IsAvailable, AvailabilityReason.Manual, IngredientId: null, version) { StoreId = item.StoreId });
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> SetRecipe(Guid id, RecipeRequest body, CatalogDbContext db, MenuPublisher publisher, CancellationToken ct)
    {
        var item = await Items(db, tracked: true).SingleOrDefaultAsync(i => i.Id == id && !i.IsDeleted, ct);
        if (item is null)
        {
            return TypedResults.NotFound();
        }

        var groupIds = item.ModifierGroups.Select(g => g.GroupId).ToList();
        var options = await db.ModifierOptions.Include(o => o.Effects).Where(o => groupIds.Contains(o.GroupId)).ToListAsync(ct);
        var errors = MenuValidator.Recipe(
            body, item.Sizes.Select(s => s.SizeCode).ToHashSet(StringComparer.Ordinal), options.Select(o => o.Id).ToHashSet());
        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        await using var transaction = await publisher.BeginAsync(ct);
        Collections.Sync(
            item.RecipeLines,
            (body.Sizes ?? []).SelectMany(s => (s.Ingredients ?? []).Select(l => new RecipeLine
            {
                MenuItemId = id,
                SizeCode = s.SizeCode!,
                IngredientId = l.IngredientId!.Value,
                Quantity = l.Quantity!.Value,
                Unit = l.Unit!,
            })),
            l => (l.SizeCode, l.IngredientId),
            (current, wanted) => (current.Quantity, current.Unit) = (wanted.Quantity, wanted.Unit));

        // Effects belong to the options, which other items may share: those items get a new RecipeChanged as well.
        var effectsChanged = false;
        var wantedEffects = (body.ModifierEffects ?? []).ToLookup(e => e.OptionId!.Value);
        foreach (var option in options)
        {
            effectsChanged |= Collections.Sync(
                option.Effects,
                wantedEffects[option.Id].Select(e => new ModifierEffect
                {
                    OptionId = option.Id,
                    IngredientId = e.IngredientId!.Value,
                    QuantityDelta = e.QuantityDelta!.Value,
                    ReplacesIngredientId = e.ReplacesIngredientId,
                }),
                e => e.IngredientId,
                (current, wanted) => (current.QuantityDelta, current.ReplacesIngredientId) = (wanted.QuantityDelta, wanted.ReplacesIngredientId));
        }

        await db.SaveChangesAsync(ct);
        var affected = effectsChanged
            ? await db.MenuItems.Where(i => !i.IsDeleted && i.ModifierGroups.Any(g => groupIds.Contains(g.GroupId))).Select(i => i.Id).ToListAsync(ct)
            : [];
        await publisher.RecipesChangedAsync([.. affected.Append(id).Distinct()], ct);
        await publisher.CommitAsync(transaction, ct);
        return TypedResults.Ok(await ResponseAsync(db, id, ct));
    }

    private static void Apply(MenuItem item, ItemRequest body, TaxCategory taxCategory, Station station)
    {
        item.CategoryId = body.CategoryId!.Value;
        item.Name = body.Name!.Trim();
        item.Description = string.IsNullOrWhiteSpace(body.Description) ? null : body.Description.Trim();
        item.TaxCategory = taxCategory;
        item.Station = station;
        item.IsCombo = body.IsCombo == true;
        item.Calories = body.Calories;
        var allergens = Allergens(body.Allergens);
        if (!allergens.SequenceEqual(item.Allergens, StringComparer.Ordinal))
        {
            item.Allergens = allergens;
        }

        Collections.Sync(
            item.Sizes,
            body.Sizes!.Select((s, i) => new MenuItemSize { MenuItemId = item.Id, SizeCode = s.SizeCode!.Trim(), Name = s.Name!.Trim(), Price = s.Price!.Value, SortOrder = i }),
            s => s.SizeCode,
            (current, wanted) => (current.Name, current.Price, current.SortOrder) = (wanted.Name, wanted.Price, wanted.SortOrder));
        Collections.Sync(
            item.ModifierGroups,
            (body.ModifierGroupIds ?? []).Select((g, i) => new MenuItemModifierGroup { MenuItemId = item.Id, GroupId = g, SortOrder = i }),
            g => g.GroupId,
            (current, wanted) => current.SortOrder = wanted.SortOrder);
        Collections.Sync(
            item.ComboComponents,
            item.IsCombo
                ? body.ComboComponents!.Select(c => new ComboComponent { ComboItemId = item.Id, ComponentItemId = c.MenuItemId!.Value, SizeCode = c.SizeCode, Quantity = c.Quantity!.Value })
                : [],
            c => c.ComponentItemId,
            (current, wanted) => (current.SizeCode, current.Quantity) = (wanted.SizeCode, wanted.Quantity));
    }

    internal static List<string> Allergens(IReadOnlyList<string>? allergens) =>
        [.. (allergens ?? []).Select(a => a.Trim().ToLowerInvariant()).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The rules that need the database: category, modifier groups and combo components exist in this store.</summary>
    private static async Task CheckReferencesAsync(CatalogDbContext db, ItemRequest body, Guid itemId, Dictionary<string, string[]> errors, CancellationToken ct)
    {
        if (body.CategoryId is { } categoryId && !await db.Categories.AnyAsync(c => c.Id == categoryId, ct))
        {
            errors.TryAdd("categoryId", ["No such category in this store."]);
        }

        if (body.ModifierGroupIds is { Count: > 0 } groupIds)
        {
            var known = await db.ModifierGroups.Where(g => groupIds.Contains(g.Id)).Select(g => g.Id).ToListAsync(ct);
            if (groupIds.Except(known).Any())
            {
                errors.TryAdd("modifierGroupIds", ["No such modifier group in this store."]);
            }
        }

        if (body.IsCombo != true || body.ComboComponents is not { Count: > 0 } components)
        {
            return;
        }

        var ids = components.Select(c => c.MenuItemId).OfType<Guid>().ToList();
        var parts = await db.MenuItems.AsNoTracking().Include(i => i.Sizes)
            .Where(i => ids.Contains(i.Id) && !i.IsDeleted)
            .ToDictionaryAsync(i => i.Id, ct);
        for (var i = 0; i < components.Count; i++)
        {
            if (components[i].MenuItemId is not { } partId)
            {
                continue;
            }

            if (partId == itemId || !parts.TryGetValue(partId, out var part))
            {
                errors.TryAdd($"comboComponents[{i}].menuItemId", ["No such item in this store."]);
            }
            else if (part.IsCombo)
            {
                errors.TryAdd($"comboComponents[{i}].menuItemId", ["A combo cannot contain another combo."]);
            }
            else if (components[i].SizeCode is { } size && part.Sizes.All(s => s.SizeCode != size))
            {
                errors.TryAdd($"comboComponents[{i}].sizeCode", [$"One of the component's sizes: {string.Join(", ", part.Sizes.Select(s => s.SizeCode))}."]);
            }
        }
    }

    private static IQueryable<MenuItem> Items(CatalogDbContext db, bool tracked = false) =>
        (tracked ? db.MenuItems : db.MenuItems.AsNoTracking()).AsSplitQuery()
            .Include(i => i.Sizes).Include(i => i.ModifierGroups).Include(i => i.ComboComponents).Include(i => i.RecipeLines);

    private static async Task<ItemResponse?> ResponseAsync(CatalogDbContext db, Guid id, CancellationToken ct)
    {
        var item = await Items(db).SingleOrDefaultAsync(i => i.Id == id, ct);
        return item is null ? null : ToResponse(item, await EffectsAsync(db, [item], ct));
    }

    private static async Task<ILookup<Guid, ModifierEffect>> EffectsAsync(CatalogDbContext db, IReadOnlyCollection<MenuItem> items, CancellationToken ct)
    {
        var groupIds = items.SelectMany(i => i.ModifierGroups).Select(g => g.GroupId).Distinct().ToList();
        var effects = await db.ModifierOptions.AsNoTracking()
            .Where(o => groupIds.Contains(o.GroupId))
            .SelectMany(o => o.Effects.Select(e => new { o.GroupId, Effect = e }))
            .ToListAsync(ct);
        return effects.ToLookup(e => e.GroupId, e => e.Effect);
    }

    private static ItemResponse ToResponse(MenuItem i, ILookup<Guid, ModifierEffect> effectsByGroup)
    {
        var entry = MenuReader.ToEntry(i);
        var effects = i.ModifierGroups.SelectMany(g => effectsByGroup[g.GroupId])
            .OrderBy(e => e.OptionId).ThenBy(e => e.IngredientId)
            .Select(MenuPublisher.ToEffect)
            .ToList();
        return new ItemResponse(
            i.Id, i.CategoryId, i.Name, i.Description, i.TaxCategory, i.Station, i.IsCombo, i.Calories, i.Allergens,
            entry.Sizes, entry.ModifierGroupIds, entry.ComboComponents, entry.Image, i.IsAvailable, entry.AvailabilityReason,
            i.AvailabilityNote, i.IsDeleted, i.Version, new RecipeResponse(MenuPublisher.Recipe(i), effects));
    }

    internal static ProblemHttpResult NoStore() => TypedResults.Problem(
        "The account has no store: device and staff accounts need the store attribute; owners send X-Store-Id.",
        statusCode: StatusCodes.Status400BadRequest);
}

/// <summary>Replaces a child collection with the wanted rows, matched by key: keeps and updates matches, adds and removes the rest.</summary>
internal static class Collections
{
    /// <summary>Returns whether anything was added, removed or updated.</summary>
    public static bool Sync<T, TKey>(List<T> current, IEnumerable<T> wanted, Func<T, TKey> key, Action<T, T> update)
        where TKey : notnull
    {
        var byKey = wanted.ToDictionary(key);
        var changed = current.RemoveAll(c => !byKey.ContainsKey(key(c))) > 0;
        foreach (var (k, row) in byKey)
        {
            var existing = current.FirstOrDefault(c => EqualityComparer<TKey>.Default.Equals(key(c), k));
            if (existing is null)
            {
                current.Add(row);
                changed = true;
            }
            else
            {
                var before = System.Text.Json.JsonSerializer.Serialize(existing);
                update(existing, row);
                changed |= before != System.Text.Json.JsonSerializer.Serialize(existing);
            }
        }

        return changed;
    }
}

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using CoffeeShop.Catalog.Contracts.Events;
using CoffeeShop.Messaging.Testing;
using CoffeeShop.Persistence;
using CoffeeShop.Security;
using CoffeeShop.Security.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace CoffeeShop.Catalog.Tests;

/// <summary>Menu admin and read API end to end against Postgres, with the outbox as the event sink (T16).</summary>
[Trait("Category", "Integration")]
[Collection(CatalogAppCollection.Name)]
public sealed class MenuApiTests(CatalogApp catalog)
{
    private const string Admin = "/api/catalog/admin";
    private const string Menu = "/api/catalog/menu";
    private readonly Guid _store = Guid.CreateVersion7();
    private readonly Guid _beans = Guid.CreateVersion7();
    private readonly Guid _wholeMilk = Guid.CreateVersion7();
    private readonly Guid _oatMilk = Guid.CreateVersion7();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private TestCaller Manager => field ??= TestCaller.User(CoffeeShopRoles.Manager, _store);

    private TestCaller Pos => field ??= TestCaller.Device(_store);

    [Fact]
    public async Task A_latte_with_sizes_modifiers_allergens_and_recipe_reaches_the_pos_menu_with_an_etag()
    {
        var watch = Stopwatch.StartNew();
        var (latte, milk, syrup) = await CreateLatteAsync();
        await PutRecipeAsync(latte, milk);

        using var first = await SendAsync(Pos, HttpMethod.Get, Menu);
        watch.Stop();
        var menu = await first.Content.ReadFromJsonAsync<JsonElement>(Ct);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"create → menu took {watch.Elapsed}");
        var coffee = menu.GetProperty("categories").EnumerateArray().Single();
        Assert.Equal("Coffee", coffee.GetProperty("name").GetString());
        var item = coffee.GetProperty("items").EnumerateArray().Single();
        Assert.Equal(latte, item.GetProperty("id").GetGuid());
        Assert.Equal(["S", "M", "L"], item.GetProperty("sizes").EnumerateArray().Select(s => s.GetProperty("sizeCode").GetString()));
        Assert.Equal([milk, syrup], item.GetProperty("modifierGroupIds").EnumerateArray().Select(g => g.GetGuid()));
        Assert.Equal(["milk"], item.GetProperty("allergens").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("PreparedFoodAndDrink", item.GetProperty("taxCategory").GetString());
        Assert.Equal("Bar", item.GetProperty("station").GetString());
        var oat = menu.GetProperty("modifierGroups").EnumerateArray().Single(g => g.GetProperty("id").GetGuid() == milk)
            .GetProperty("options").EnumerateArray().Single(o => o.GetProperty("name").GetString() == "Oat milk");
        Assert.Equal(0.75m, oat.GetProperty("priceDelta").GetDecimal());

        // Unchanged → 304; a cashier's "86" from the POS → a new menu.
        var etag = first.Headers.ETag!;
        using var unchanged = await SendAsync(Pos, HttpMethod.Get, Menu, ifNoneMatch: etag);
        var cashier = await Pos.WithStaffAsync(catalog.Tokens, Guid.CreateVersion7(), CoffeeShopRoles.Cashier, Ct);
        using var soldOut = await SendAsync(cashier, HttpMethod.Patch, $"{Admin}/items/{latte}/availability", new { isAvailable = false, reason = "out of milk" });
        using var changed = await SendAsync(Pos, HttpMethod.Get, Menu, ifNoneMatch: etag);

        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, soldOut.StatusCode);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        var after = await changed.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.False(after.GetProperty("categories")[0].GetProperty("items")[0].GetProperty("isAvailable").GetBoolean());
    }

    [Fact]
    public async Task Invalid_input_returns_400_with_a_field_error_for_every_rule()
    {
        var category = await CreateCategoryAsync("Coffee");
        var latte = await CreateItemAsync(LatteBody(category));
        var combo = await CreateItemAsync(new
        {
            categoryId = category,
            name = "Latte and croissant",
            taxCategory = "PreparedFoodAndDrink",
            isCombo = true,
            sizes = new[] { new { sizeCode = "R", name = "Regular", price = 7.00m } },
            comboComponents = new[] { new { menuItemId = latte, sizeCode = "M", quantity = 1 } },
        });

        var errors = await ErrorsAsync(HttpMethod.Post, $"{Admin}/items", new
        {
            categoryId = Guid.CreateVersion7(),
            name = new string('x', 61),
            description = new string('x', 301),
            taxCategory = "Coffee",
            station = "Kitchen",
            sizes = new[] { new { sizeCode = "M", name = "Medium", price = -1m } },
            modifierGroupIds = new[] { Guid.CreateVersion7() },
        });
        var comboErrors = await ErrorsAsync(HttpMethod.Post, $"{Admin}/items", new
        {
            categoryId = category,
            name = "Combo of combos",
            taxCategory = "PreparedFoodAndDrink",
            isCombo = true,
            sizes = new[] { new { sizeCode = "R", name = "Regular", price = 9m } },
            comboComponents = new[] { new { menuItemId = combo, sizeCode = (string?)null, quantity = 1 }, new { menuItemId = latte, sizeCode = (string?)"XL", quantity = 1 } },
        });
        var noSizes = await ErrorsAsync(HttpMethod.Post, $"{Admin}/items", new { categoryId = category, name = "Mocha", taxCategory = "PreparedFoodAndDrink" });
        var group = await ErrorsAsync(HttpMethod.Post, $"{Admin}/modifier-groups", new { name = "Milk", minSelect = 2, maxSelect = 1, options = new[] { new { name = "Oat", priceDelta = 0.75m } } });
        var recipe = await ErrorsAsync(HttpMethod.Put, $"{Admin}/items/{latte}/recipe", new { sizes = new[] { new { sizeCode = "XL", ingredients = new[] { new { ingredientId = _beans, quantity = 18m, unit = "oz" } } } } });
        var availability = await ErrorsAsync(HttpMethod.Patch, $"{Admin}/items/{latte}/availability", new { reason = "?" });

        Assert.Equal(["categoryId", "description", "modifierGroupIds", "name", "sizes[0].price", "station", "taxCategory"], errors);
        Assert.Equal(["comboComponents[0].menuItemId", "comboComponents[1].sizeCode"], comboErrors);
        Assert.Equal(["sizes"], noSizes);
        Assert.Equal(["minSelect"], group);
        Assert.Equal(["sizes[0].ingredients[0].unit", "sizes[0].sizeCode"], recipe);
        Assert.Equal(["isAvailable"], availability);
    }

    [Fact]
    public async Task Every_change_publishes_its_events_with_an_increasing_version()
    {
        var (latte, milk, _) = await CreateLatteAsync();
        var key = latte.ToString();

        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/items/{latte}", LatteBody(await CategoryOfAsync(latte), [milk], mediumPrice: 4.75m));
        await SendOkAsync(Manager, HttpMethod.Patch, $"{Admin}/items/{latte}/availability", new { isAvailable = false });
        await SendOkAsync(Manager, HttpMethod.Patch, $"{Admin}/items/{latte}/availability", new { isAvailable = false }); // no change, no event
        await PutRecipeAsync(latte, milk);
        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/modifier-groups/{milk}", Repriced(await GroupAsync(milk), "Oat milk", 0.85m));
        await SendOkAsync(Manager, HttpMethod.Delete, $"{Admin}/items/{latte}");

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var changes = await db.OutboxEventsAsync<MenuItemChanged>(key, Ct);
        Assert.Equal([1L, 2, 3, 5, 6], changes.Select(c => c.Version));
        Assert.Equal(4.75m, changes[1].Sizes.Single(s => s.SizeCode == "M").Price);
        Assert.False(changes[2].IsAvailable);
        Assert.Equal(0.85m, changes[3].ModifierGroups.Single().Options.Single(o => o.Name == "Oat milk").PriceDelta);
        Assert.True(changes[4].IsDeleted);
        Assert.All(changes, c => Assert.Equal(_store, c.StoreId));

        var price = await db.ShouldHavePublishedAsync<PriceChanged>(key, Ct);
        Assert.Equal(new PriceChanged(latte, "M", 4.50m, 4.75m, 2) { StoreId = _store, OccurredAt = price.OccurredAt }, price);
        var availability = await db.ShouldHavePublishedAsync<MenuItemAvailabilityChanged>(key, Ct);
        Assert.Equal((false, AvailabilityReason.Manual, 3L), (availability.IsAvailable, availability.Reason, availability.Version));
        var recipe = await db.ShouldHavePublishedAsync<RecipeChanged>(key, Ct);
        Assert.Equal(4, recipe.Version);
        Assert.Equal(["L", "M", "S"], recipe.Recipes.Select(r => r.SizeCode));
        Assert.Equal(new ModifierEffect(OatOption(await GroupAsync(milk)), _oatMilk, 0m, _wholeMilk), recipe.ModifierEffects.Single());

        // The deleted item leaves the snapshot: its last values are tombstones.
        var snapshot = (await db.SnapshotRowsAsync(CatalogTopics.MenuSnapshot, Ct)).Where(r => r.StoreId == _store).ToList();
        Assert.Null(snapshot.Last(r => r.Key == $"menu:{latte}").Payload);
        Assert.Null(snapshot.Last(r => r.Key == $"recipe:{latte}").Payload);
    }

    [Fact]
    public async Task Consumers_rebuild_the_full_menu_from_the_snapshot_topic_alone()
    {
        var (latte, milk, syrup) = await CreateLatteAsync();
        await PutRecipeAsync(latte, milk);
        var category = await CategoryOfAsync(latte);
        var mocha = await CreateItemAsync(LatteBody(category, [milk, syrup]) with { Name = "Mocha" });
        var tea = await CreateItemAsync(LatteBody(category, []) with { Name = "Tea" });
        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/categories/{category}", new { name = "Hot drinks", sortOrder = 1 });
        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/modifier-groups/{syrup}", Repriced(await GroupAsync(syrup), "Vanilla", 0.60m));
        await SendOkAsync(Manager, HttpMethod.Delete, $"{Admin}/items/{tea}");

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var rows = (await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().SnapshotRowsAsync(CatalogTopics.MenuSnapshot, Ct))
            .Where(r => r.StoreId == _store);
        var compacted = new Dictionary<string, SnapshotRow>();
        foreach (var row in rows)
        {
            if (row.Payload is null)
            {
                compacted.Remove(row.Key);
            }
            else
            {
                compacted[row.Key] = row;
            }
        }

        var items = compacted.Where(r => r.Key.StartsWith("menu:", StringComparison.Ordinal)).Select(r => r.Value.As<MenuItemChanged>()!).ToDictionary(i => i.MenuItemId);
        var recipes = compacted.Where(r => r.Key.StartsWith("recipe:", StringComparison.Ordinal)).Select(r => r.Value.As<RecipeChanged>()!).ToList();
        var current = (await GetAsync(Manager, $"{Admin}/items")).EnumerateArray().ToDictionary(i => i.GetProperty("id").GetGuid());

        Assert.Equal(current.Keys.Order(), items.Keys.Order());
        Assert.Equal([latte, mocha], items.Keys.Order());
        Assert.All(items.Values, i => Assert.Equal(current[i.MenuItemId].GetProperty("version").GetInt64(), i.Version));
        Assert.All(items.Values, i => Assert.Equal("Hot drinks", i.CategoryName));
        Assert.Equal(0.60m, items[mocha].ModifierGroups.Single(g => g.GroupId == syrup).Options.Single().PriceDelta);
        Assert.Equal(latte, recipes.Single().MenuItemId);
    }

    [Fact]
    public async Task All_admin_changes_are_audited_with_the_actor()
    {
        var (latte, milk, _) = await CreateLatteAsync();
        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/items/{latte}", LatteBody(await CategoryOfAsync(latte), [milk], mediumPrice: 4.95m));

        await using var scope = catalog.App.Services.CreateAsyncScope();
        var audit = await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Set<AuditLogEntry>().AsNoTracking()
            .Where(a => a.StoreId == _store)
            .OrderBy(a => a.At)
            .ToListAsync(Ct);

        Assert.Contains(audit, a => a is { Entity: "Category", Action: "create" });
        Assert.Contains(audit, a => a is { Entity: "ModifierGroup", Action: "create" });
        Assert.Contains(audit, a => a is { Entity: "ModifierOption", Action: "create" });
        Assert.Contains(audit, a => a.Entity == "MenuItem" && a.Action == "create" && a.EntityId == latte.ToString());
        var price = Assert.Single(audit, a => a is { Entity: "MenuItemSize", Action: "update" });
        Assert.Equal($"{latte},M", price.EntityId);
        Assert.Equal(4.50m, JsonDocument.Parse(price.Before!).RootElement.GetProperty("price").GetDecimal());
        Assert.Equal(4.95m, JsonDocument.Parse(price.After!).RootElement.GetProperty("price").GetDecimal());
        Assert.All(audit, a => Assert.Equal((Manager.ObjectId.ToString(), CoffeeShopRoles.Manager), (a.ActorId, a.ActorRole)));
        Assert.DoesNotContain(audit, a => a.Entity == "MenuItem" && a.Action == "update"); // only the version moved
    }

    [Fact]
    public async Task An_uploaded_image_is_stored_as_800_and_200_px_webp_and_served_with_long_caching()
    {
        var (latte, _, _) = await CreateLatteAsync();
        using var png = Png(1600, 1200);

        using var upload = await UploadAsync(latte, png, "image/png");
        var urls = await upload.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var url = urls.GetProperty("url").GetString()!;
        var thumbnail = urls.GetProperty("thumbnailUrl").GetString()!;

        Assert.Equal(HttpStatusCode.OK, upload.StatusCode);
        Assert.Matches($"^/api/catalog/images/{_store}/{latte}/[0-9a-f]{{16}}\\.webp$", url);
        Assert.Equal(url.Replace(".webp", "-200.webp", StringComparison.Ordinal), thumbnail);

        using var large = await catalog.Client.GetAsync(url, Ct); // anonymous, as an <img> tag asks
        using var small = await catalog.Client.GetAsync(thumbnail, Ct);
        Assert.Equal(HttpStatusCode.OK, large.StatusCode);
        Assert.Equal("image/webp", large.Content.Headers.ContentType!.MediaType);
        Assert.Contains("immutable", large.Headers.CacheControl!.ToString(), StringComparison.Ordinal);
        Assert.Equal((800, 600), Size(await large.Content.ReadAsByteArrayAsync(Ct)));
        Assert.Equal((200, 150), Size(await small.Content.ReadAsByteArrayAsync(Ct)));
        Assert.Equal(url, (await GetAsync(Pos, Menu)).GetProperty("categories")[0].GetProperty("items")[0].GetProperty("image").GetProperty("url").GetString());

        using var notAnImage = await UploadAsync(latte, new MemoryStream("not an image"u8.ToArray()), "image/png");
        using var pdf = await UploadAsync(latte, Png(10, 10), "application/pdf");
        using var missing = await catalog.Client.GetAsync($"/api/catalog/images/{_store}/{latte}/0000000000000000.webp", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, notAnImage.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, pdf.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Stores_see_only_their_own_menu()
    {
        var (latte, _, _) = await CreateLatteAsync();
        var other = TestCaller.User(CoffeeShopRoles.Manager, Guid.CreateVersion7());

        using var get = await SendAsync(other, HttpMethod.Get, $"{Admin}/items/{latte}");
        using var update = await SendAsync(other, HttpMethod.Patch, $"{Admin}/items/{latte}/availability", new { isAvailable = false });
        var menu = await GetAsync(other, Menu);

        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Empty(menu.GetProperty("categories").EnumerateArray());
    }

    [Fact]
    public async Task Items_in_use_cannot_be_removed_from_under_a_combo_or_a_category()
    {
        var (latte, _, _) = await CreateLatteAsync();
        var category = await CategoryOfAsync(latte);
        var combo = await CreateItemAsync(new
        {
            categoryId = category,
            name = "Latte and croissant",
            taxCategory = "PreparedFoodAndDrink",
            isCombo = true,
            sizes = new[] { new { sizeCode = "R", name = "Regular", price = 7.00m } },
            comboComponents = new[] { new { menuItemId = latte, sizeCode = "M", quantity = 1 } },
        });

        using var deleteLatte = await SendAsync(Manager, HttpMethod.Delete, $"{Admin}/items/{latte}");
        using var deleteCategory = await SendAsync(Manager, HttpMethod.Delete, $"{Admin}/categories/{category}");
        await SendOkAsync(Manager, HttpMethod.Delete, $"{Admin}/items/{combo}");
        await SendOkAsync(Manager, HttpMethod.Delete, $"{Admin}/items/{latte}");
        await SendOkAsync(Manager, HttpMethod.Delete, $"{Admin}/categories/{category}");

        Assert.Equal(HttpStatusCode.Conflict, deleteLatte.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deleteCategory.StatusCode);
        Assert.Empty((await GetAsync(Pos, Menu)).GetProperty("categories").EnumerateArray());
    }

    private async Task<(Guid Latte, Guid Milk, Guid Syrup)> CreateLatteAsync()
    {
        var category = await CreateCategoryAsync("Coffee");
        var milk = (await SendJsonAsync(Manager, HttpMethod.Post, $"{Admin}/modifier-groups", MilkBody(0.75m), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var syrup = (await SendJsonAsync(Manager, HttpMethod.Post, $"{Admin}/modifier-groups", SyrupBody(0.50m), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var latte = await CreateItemAsync(LatteBody(category, [milk, syrup]));
        return (latte, milk, syrup);
    }

    private async Task PutRecipeAsync(Guid latte, Guid milk)
    {
        var oat = OatOption(await GroupAsync(milk));
        Ingredient[] Lines(decimal ml) => [new(_beans, 18m, "g"), new(_wholeMilk, ml, "ml")];
        await SendOkAsync(Manager, HttpMethod.Put, $"{Admin}/items/{latte}/recipe", new
        {
            sizes = new[] { new { sizeCode = "S", ingredients = Lines(180m) }, new { sizeCode = "M", ingredients = Lines(240m) }, new { sizeCode = "L", ingredients = Lines(300m) } },
            modifierEffects = new[] { new { optionId = oat, ingredientId = _oatMilk, quantityDelta = 0m, replacesIngredientId = (Guid?)_wholeMilk } },
        });
    }

    private sealed record Ingredient(Guid IngredientId, decimal Quantity, string Unit);

    private sealed record ItemBody(
        Guid CategoryId, string Name, string Description, string TaxCategory, int Calories, string[] Allergens, object[] Sizes, Guid[] ModifierGroupIds);

    private static ItemBody LatteBody(Guid category, Guid[]? groups = null, decimal mediumPrice = 4.50m) => new(
        category, "Latte", "Espresso with steamed milk", "PreparedFoodAndDrink", 190, ["Milk"],
        [new { sizeCode = "S", name = "Small", price = 4.00m }, new { sizeCode = "M", name = "Medium", price = mediumPrice }, new { sizeCode = "L", name = "Large", price = 5.00m }],
        groups ?? []);

    private static object MilkBody(decimal oatPrice) => new
    {
        name = "Milk",
        minSelect = 0,
        maxSelect = 1,
        options = new object[] { new { name = "Whole milk", priceDelta = 0m, allergens = new[] { "milk" } }, new { name = "Oat milk", priceDelta = oatPrice, allergens = new[] { "oats" } } },
    };

    private static object SyrupBody(decimal vanillaPrice) => new
    {
        name = "Syrup",
        minSelect = 0,
        maxSelect = 3,
        options = new[] { new { name = "Vanilla", priceDelta = vanillaPrice } },
    };

    /// <summary>The group as it is, with a new price for one option: options keep their ids.</summary>
    private static object Repriced(JsonElement group, string option, decimal price) => new
    {
        name = group.GetProperty("name").GetString(),
        minSelect = group.GetProperty("minSelect").GetInt32(),
        maxSelect = group.GetProperty("maxSelect").GetInt32(),
        options = group.GetProperty("options").EnumerateArray().Select(o => new
        {
            id = o.GetProperty("id").GetGuid(),
            name = o.GetProperty("name").GetString(),
            priceDelta = o.GetProperty("name").GetString() == option ? price : o.GetProperty("priceDelta").GetDecimal(),
            allergens = o.GetProperty("allergens").EnumerateArray().Select(a => a.GetString()).ToArray(),
        }).ToArray(),
    };

    private static Guid OatOption(JsonElement group) =>
        group.GetProperty("options").EnumerateArray().Single(o => o.GetProperty("name").GetString() == "Oat milk").GetProperty("id").GetGuid();

    private Task<JsonElement> GroupAsync(Guid id) => GetAsync(Manager, $"{Admin}/modifier-groups/{id}");

    private async Task<Guid> CategoryOfAsync(Guid item) => (await GetAsync(Manager, $"{Admin}/items/{item}")).GetProperty("categoryId").GetGuid();

    private async Task<Guid> CreateCategoryAsync(string name) =>
        (await SendJsonAsync(Manager, HttpMethod.Post, $"{Admin}/categories", new { name, sortOrder = 1 }, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private async Task<Guid> CreateItemAsync(object body) =>
        (await SendJsonAsync(Manager, HttpMethod.Post, $"{Admin}/items", body, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private async Task<string[]> ErrorsAsync(HttpMethod method, string path, object body)
    {
        var problem = await SendJsonAsync(Manager, method, path, body, HttpStatusCode.BadRequest);
        return [.. problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal)];
    }

    private async Task<JsonElement> GetAsync(TestCaller caller, string path) => await SendJsonAsync(caller, HttpMethod.Get, path, null, HttpStatusCode.OK);

    private async Task SendOkAsync(TestCaller caller, HttpMethod method, string path, object? body = null)
    {
        using var response = await SendAsync(caller, method, path, body);
        Assert.True(response.IsSuccessStatusCode, $"{method} {path}: {response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private async Task<JsonElement> SendJsonAsync(TestCaller caller, HttpMethod method, string path, object? body, HttpStatusCode expected)
    {
        using var response = await SendAsync(caller, method, path, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(expected == response.StatusCode, $"{method} {path}: expected {expected}, got {response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<HttpResponseMessage> SendAsync(TestCaller caller, HttpMethod method, string path, object? body = null, EntityTagHeaderValue? ifNoneMatch = null)
    {
        using var request = caller.Authorize(new HttpRequestMessage(method, path));
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType());
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.IfNoneMatch.Add(ifNoneMatch);
        }

        return await catalog.Client.SendAsync(request, Ct);
    }

    private async Task<HttpResponseMessage> UploadAsync(Guid item, Stream content, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", "latte.png");
        using var request = Manager.Authorize(new HttpRequestMessage(HttpMethod.Post, $"{Admin}/items/{item}/image") { Content = form });
        return await catalog.Client.SendAsync(request, Ct);
    }

    private static MemoryStream Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SaddleBrown);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return new MemoryStream(data.ToArray());
    }

    private static (int Width, int Height) Size(byte[] webp)
    {
        using var codec = SKCodec.Create(new MemoryStream(webp));
        Assert.Equal(SKEncodedImageFormat.Webp, codec.EncodedFormat);
        return (codec.Info.Width, codec.Info.Height);
    }
}

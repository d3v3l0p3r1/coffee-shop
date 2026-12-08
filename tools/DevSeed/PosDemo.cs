using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoffeeShop.DevSeed;

/// <summary>
/// Demo data for a local POS (T20): a small menu with sizes, modifier groups and allergens, and three staff members
/// with PINs, in the Manhattan store. Uses the public API with a manager token from the development issuer
/// (<c>POST /dev/token</c>), so it only works against a host in Development. Fixed ids: running it again changes nothing.
/// </summary>
public static class PosDemo
{
    public static readonly Guid ManhattanStoreId = Guid.Parse("019b0000-0000-7000-8000-000000000001");

    /// <summary>The demo staff: name, role, PIN.</summary>
    public static readonly (Guid Id, string Name, string Role, string Pin)[] Staff =
    [
        (Guid.Parse("019b0000-0000-7000-8000-00000000d001"), "Alex", "Cashier", "1234"),
        (Guid.Parse("019b0000-0000-7000-8000-00000000d002"), "Sam", "Barista", "2345"),
        (Guid.Parse("019b0000-0000-7000-8000-00000000d003"), "Morgan", "Manager", "9876"),
    ];

    /// <summary>Demo menu items (fixed ids).</summary>
    public static readonly Guid LatteId = Guid.Parse("019b0000-0000-7000-8000-00000000b001");
    public static readonly Guid AmericanoId = Guid.Parse("019b0000-0000-7000-8000-00000000b002");
    public static readonly Guid CroissantId = Guid.Parse("019b0000-0000-7000-8000-00000000b004");
    public static readonly Guid OatMilkId = Guid.Parse("019b0000-0000-7000-8000-00000000a012");
    public static readonly Guid ExtraShotId = Guid.Parse("019b0000-0000-7000-8000-00000000a021");

    private static readonly string[] ManagerRole = ["Manager"];
    private static readonly string[] PosDeviceRole = ["PosDevice"];
    private static readonly string[] MilkAllergens = ["milk"];
    private static readonly string[] GlutenAllergens = ["gluten"];

    private static readonly Guid Coffee = Guid.Parse("019b0000-0000-7000-8000-00000000c001");
    private static readonly Guid Food = Guid.Parse("019b0000-0000-7000-8000-00000000c002");
    private static readonly Guid Milk = Guid.Parse("019b0000-0000-7000-8000-00000000a001");
    private static readonly Guid Extras = Guid.Parse("019b0000-0000-7000-8000-00000000a002");

    /// <summary>Seeds through <paramref name="api"/> (base address = the host). Returns the number of objects created.</summary>
    public static async Task<int> SeedAsync(HttpClient api, Guid? storeId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(api);
        using var token = await api.PostAsJsonAsync("dev/token", new { roles = ManagerRole, storeId = storeId ?? ManhattanStoreId }, ct);
        if (!token.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"POST /dev/token answered {(int)token.StatusCode}: is the host running in Development with Security:DevelopmentIssuer:Enabled?");
        }

        var accessToken = (await token.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("accessToken").GetString();
        var created = 0;

        async Task CreateAsync(string path, object body)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken);
            using var response = await api.SendAsync(message, ct);
            if (response.IsSuccessStatusCode)
            {
                created++;
            }
            else if (response.StatusCode is not HttpStatusCode.Conflict)
            {
                throw new InvalidOperationException($"POST {path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
            }
        }

        await CreateAsync("api/catalog/admin/categories", new { id = Coffee, name = "Coffee", sortOrder = 1 });
        await CreateAsync("api/catalog/admin/categories", new { id = Food, name = "Food", sortOrder = 2 });
        await CreateAsync("api/catalog/admin/modifier-groups", new
        {
            id = Milk,
            name = "Milk",
            minSelect = 0,
            maxSelect = 1,
            options = new object[]
            {
                new { id = Guid.Parse("019b0000-0000-7000-8000-00000000a011"), name = "Whole milk", priceDelta = 0m, allergens = MilkAllergens },
                new { id = OatMilkId, name = "Oat milk", priceDelta = 0.75m, allergens = GlutenAllergens },
            },
        });
        await CreateAsync("api/catalog/admin/modifier-groups", new
        {
            id = Extras,
            name = "Extras",
            minSelect = 0,
            maxSelect = 3,
            options = new object[]
            {
                new { id = ExtraShotId, name = "Extra shot", priceDelta = 0.90m, allergens = Array.Empty<string>() },
                new { id = Guid.Parse("019b0000-0000-7000-8000-00000000a022"), name = "Vanilla syrup", priceDelta = 0.60m, allergens = Array.Empty<string>() },
            },
        });
        await CreateAsync("api/catalog/admin/items", Item(LatteId, Coffee, "Latte", "Bar", [("S", "Small", 4.50m), ("M", "Medium", 5.25m), ("L", "Large", 5.95m)], [Milk, Extras], []));
        await CreateAsync("api/catalog/admin/items", Item(AmericanoId, Coffee, "Americano", "Bar", [("S", "Small", 3.50m), ("M", "Medium", 4.00m)], [Extras], []));
        await CreateAsync("api/catalog/admin/items", Item(Guid.Parse("019b0000-0000-7000-8000-00000000b003"), Coffee, "Cold brew", "Bar", [("M", "Medium", 4.75m)], [], []));
        await CreateAsync("api/catalog/admin/items", Item(CroissantId, Food, "Croissant", "Food", [("R", "Regular", 3.75m)], [], ["gluten", "milk"]));
        await CreateAsync("api/catalog/admin/items", Item(Guid.Parse("019b0000-0000-7000-8000-00000000b005"), Food, "Bagel with cream cheese", "Food", [("R", "Regular", 4.25m)], [], ["gluten", "milk", "sesame"]));
        foreach (var (id, name, role, pin) in Staff)
        {
            await CreateAsync("api/catalog/staff", new { id, displayName = name, role, pin });
        }

        return created;
    }

    /// <summary>
    /// Places and pays a demo order the way the counter POS does (device token, Alex's PIN, create, Development payment
    /// stub), so it reaches the barista display: a medium oat latte with an extra shot, an americano and a croissant
    /// with <paramref name="note"/>. Returns the order id and number.
    /// </summary>
    public static async Task<(Guid OrderId, int OrderNumber)> PlaceOrderAsync(
        HttpClient api, string? ticketLabel = null, bool toGo = false, string? note = null, Guid? storeId = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(api);
        using var token = await api.PostAsJsonAsync("dev/token", new { roles = PosDeviceRole, storeId = storeId ?? ManhattanStoreId }, ct);
        token.EnsureSuccessStatusCode();
        var deviceToken = (await token.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("accessToken").GetString();
        var (alexId, _, _, alexPin) = Staff[0];
        string? staffToken = null;

        async Task<JsonElement> PostAsync(string path, object body)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", deviceToken);
            if (staffToken is not null)
            {
                message.Headers.Add("X-Staff-Token", staffToken);
            }

            using var response = await api.SendAsync(message, ct);
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"POST {path} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
            }

            return response.Content.Headers.ContentLength == 0 ? default : await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }

        staffToken = (await PostAsync("api/catalog/staff/pin-sessions", new { staffId = alexId, pin = alexPin })).GetProperty("staffToken").GetString();
        var orderId = Guid.CreateVersion7();
        var order = await PostAsync("api/ordering/orders", new
        {
            orderId,
            consumptionMode = toGo ? "ToGo" : "DineIn",
            ticketLabel,
            lines = new object[]
            {
                new { lineId = Guid.CreateVersion7(), menuItemId = LatteId, sizeCode = "M", quantity = 1, modifiers = new object[] { new { optionId = OatMilkId, quantity = 1 }, new { optionId = ExtraShotId, quantity = 1 } }, notes = (string?)null },
                new { lineId = Guid.CreateVersion7(), menuItemId = AmericanoId, sizeCode = "S", quantity = 2, modifiers = Array.Empty<object>(), notes = (string?)null },
                new { lineId = Guid.CreateVersion7(), menuItemId = CroissantId, sizeCode = "R", quantity = 1, modifiers = Array.Empty<object>(), notes = note },
            },
        });
        await PostAsync("api/payments/dev/simulate-success", new { orderId, method = "Card" });
        return (orderId, order.GetProperty("orderNumber").GetInt32());
    }

    private static object Item(Guid id, Guid categoryId, string name, string station, (string Code, string Name, decimal Price)[] sizes, Guid[] groups, string[] allergens) => new
    {
        id,
        categoryId,
        name,
        taxCategory = "PreparedFoodAndDrink",
        station,
        allergens,
        sizes = sizes.Select(s => new { sizeCode = s.Code, name = s.Name, price = s.Price }),
        modifierGroupIds = groups,
    };
}

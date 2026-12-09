using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace CoffeeShop.DevSeed;

/// <summary>
/// Demo data for a local POS (T20): a small menu with sizes, modifier groups and allergens, three staff members
/// with PINs and a card reader for the fake PSP (T23), in the Manhattan store. Uses the public API with a manager token from the development issuer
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

    /// <summary>The demo card reader's PSP id (the fake PSP accepts any).</summary>
    public const string FakeReaderId = "tmr_fake_counter";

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
        // A card reader for the fake PSP (Psp:Provider=Fake): the POS uses the store's only reader.
        await CreateAsync("api/payments/terminals", new { pspReaderId = FakeReaderId, label = "Counter reader" });
        foreach (var (id, name, role, pin) in Staff)
        {
            await CreateAsync("api/catalog/staff", new { id, displayName = name, role, pin });
        }

        return created;
    }

    /// <summary>
    /// Places and pays a demo order the way the counter POS does (the demo register's device token, Alex's PIN, create,
    /// cash with the exact total into the register's drawer, opened with a $100 float when none is), so it reaches the
    /// barista display: a medium oat latte with an extra shot, an americano and a croissant with <paramref name="note"/>.
    /// Returns the order id and number.
    /// </summary>
    public static async Task<(Guid OrderId, int OrderNumber)> PlaceOrderAsync(
        HttpClient api, string? ticketLabel = null, bool toGo = false, string? note = null, Guid? storeId = null, CancellationToken ct = default)
    {
        var counter = await CounterSession.SignInAsync(api, storeId ?? ManhattanStoreId, ct);
        var orderId = Guid.CreateVersion7();
        using var created = await counter.PostAsync("api/ordering/orders", new
        {
            orderId,
            consumptionMode = toGo ? "ToGo" : "DineIn",
            ticketLabel,
            lines = DemoLines(note),
        }, ct);
        var order = await CounterSession.ReadAsync(created, ct);
        await counter.EnsureDrawerOpenAsync(ct);
        var payment = new { paymentId = Guid.CreateVersion7(), orderId, amountTendered = order.GetProperty("total").GetDecimal() };
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (true)
        {
            using var paid = await counter.PostAsync("api/payments/cash-payments", payment, ct);
            if (paid.StatusCode == HttpStatusCode.Conflict && paid.Headers.RetryAfter is not null && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(250, ct); // Payments has not seen the order yet (it arrives over Kafka)
                continue;
            }

            await CounterSession.ReadAsync(paid, ct);
            break;
        }

        return (orderId, order.GetProperty("orderNumber").GetInt32());
    }

    /// <summary>
    /// Waits until Ordering's copy of the menu has caught up with the seed (the copy fills from Kafka a moment after
    /// <see cref="SeedAsync"/>): the demo order quotes without a 409. Tests call it once after seeding.
    /// </summary>
    public static async Task WaitUntilOrderableAsync(HttpClient api, TimeSpan timeout, Guid? storeId = null, CancellationToken ct = default)
    {
        var counter = await CounterSession.SignInAsync(api, storeId ?? ManhattanStoreId, ct);
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (true)
        {
            using var quote = await counter.PostAsync("api/ordering/orders/quote", new { orderId = Guid.CreateVersion7(), consumptionMode = "DineIn", lines = DemoLines(null) }, ct);
            if (quote.IsSuccessStatusCode)
            {
                return;
            }

            if (DateTimeOffset.UtcNow > deadline)
            {
                await CounterSession.ReadAsync(quote, ct); // throws with the last answer
            }

            await Task.Delay(250, ct);
        }
    }

    private static object[] DemoLines(string? note) =>
    [
        new { lineId = Guid.CreateVersion7(), menuItemId = LatteId, sizeCode = "M", quantity = 1, modifiers = new object[] { new { optionId = OatMilkId, quantity = 1 }, new { optionId = ExtraShotId, quantity = 1 } }, notes = (string?)null },
        new { lineId = Guid.CreateVersion7(), menuItemId = AmericanoId, sizeCode = "S", quantity = 2, modifiers = Array.Empty<object>(), notes = (string?)null },
        new { lineId = Guid.CreateVersion7(), menuItemId = CroissantId, sizeCode = "R", quantity = 1, modifiers = Array.Empty<object>(), notes = note },
    ];

    /// <summary>The demo register's device (one drawer for all demo orders).</summary>
    public static readonly Guid DemoRegisterId = Guid.Parse("019b0000-0000-7000-8000-0000000d0001");

    /// <summary>The demo register's device token plus Alex's staff token, as the counter POS signs in.</summary>
    private sealed class CounterSession(HttpClient api, string deviceToken)
    {
        private string? _staffToken;

        /// <summary>Opens the register's drawer with a $100 float unless one is open.</summary>
        public async Task EnsureDrawerOpenAsync(CancellationToken ct)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "api/payments/drawer-sessions/current");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", deviceToken);
            request.Headers.Add("X-Staff-Token", _staffToken);
            using var current = await api.SendAsync(request, ct);
            if (current.StatusCode == HttpStatusCode.NotFound)
            {
                using var opened = await PostAsync("api/payments/drawer-sessions", new { id = Guid.CreateVersion7(), openingFloat = 100.00m }, ct);
                if (opened.StatusCode != HttpStatusCode.Conflict) // opened by a parallel demo order meanwhile
                {
                    await ReadAsync(opened, ct);
                }
            }
            else
            {
                await ReadAsync(current, ct);
            }
        }

        public static async Task<CounterSession> SignInAsync(HttpClient api, Guid storeId, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(api);
            using var token = await api.PostAsJsonAsync("dev/token", new { roles = PosDeviceRole, storeId, objectId = DemoRegisterId }, ct);
            token.EnsureSuccessStatusCode();
            var session = new CounterSession(api, (await token.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("accessToken").GetString()!);
            var (alexId, _, _, alexPin) = Staff[0];
            using var pin = await session.PostAsync("api/catalog/staff/pin-sessions", new { staffId = alexId, pin = alexPin }, ct);
            session._staffToken = (await ReadAsync(pin, ct)).GetProperty("staffToken").GetString();
            return session;
        }

        public async Task<HttpResponseMessage> PostAsync(string path, object body, CancellationToken ct)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            message.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", deviceToken);
            if (_staffToken is not null)
            {
                message.Headers.Add("X-Staff-Token", _staffToken);
            }

            return await api.SendAsync(message, ct);
        }

        /// <summary>The JSON body of a success; otherwise throws with the status and the problem.</summary>
        public static async Task<JsonElement> ReadAsync(HttpResponseMessage response, CancellationToken ct)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw new InvalidOperationException(
                    $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
            }

            return response.Content.Headers.ContentLength == 0 ? default : await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }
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

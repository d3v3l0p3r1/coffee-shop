using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Aspire.Hosting;
using Aspire.Hosting.Testing;
using Npgsql;

namespace CoffeeShop.AppHost.Tests.Scenarios;

/// <summary>
/// A shop of its own for one scenario class (T33), so the scenarios never see each other's orders, drawers or day
/// closes in the shared AppHost: a new store (New York, 8.875 %, cash rounding 0.05) created by an owner, a small menu,
/// a manager with a PIN signed in on a register (device token plus staff token, as the POS does), a fake card reader,
/// an open drawer with a $100 float, and a barista display. Everything goes through the public HTTP APIs.
/// </summary>
internal sealed class E2EShop : IDisposable
{
    public const decimal TaxRate = 0.08875m;
    public const decimal OpeningFloat = 100.00m;
    public const string Pin = "4821";

    private static readonly string[] CustomerRoles = ["Customer"];

    /// <summary>Prices picked for the fake PSP's magic cents: Flat white to go totals 5.18 (an 18 % tip), Cortado 4.13 (declined).</summary>
    public static readonly IReadOnlyDictionary<string, decimal> Menu = new Dictionary<string, decimal>
    {
        ["Latte"] = 4.50m,      // 4.90 with tax
        ["Flat white"] = 4.76m, // 5.18 with tax: the fake reader adds an 18 % tip (0.93)
        ["Cortado"] = 3.79m,    // 4.13 with tax: the fake reader declines it
    };

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(30);

    /// <summary>The seed's proposed NY table (T17): only packaged grocery food to go and the not-taxable category are exempt.</summary>
    private static readonly (string Category, string Mode, bool Taxable)[] Rules =
    [
        ("PreparedFoodAndDrink", "DineIn", true), ("PreparedFoodAndDrink", "ToGo", true),
        ("PackagedGroceryFood", "DineIn", true), ("PackagedGroceryFood", "ToGo", false),
        ("NonFood", "DineIn", true), ("NonFood", "ToGo", true),
        ("NotTaxable", "DineIn", false), ("NotTaxable", "ToGo", false),
    ];
    private readonly Dictionary<string, Guid> _items = [];

    private E2EShop(DistributedApplication app, Guid storeId)
    {
        App = app;
        StoreId = storeId;
        Owner = app.CreateHttpClient("host");
        Pos = app.CreateHttpClient("host");
        Kds = app.CreateHttpClient("host");
    }

    public DistributedApplication App { get; }

    public Guid StoreId { get; }

    /// <summary>The owner in the back office (store setup).</summary>
    public HttpClient Owner { get; }

    /// <summary>The register with the manager signed in by PIN (cashier, refunds, cancels, drawer, day close).</summary>
    public HttpClient Pos { get; }

    /// <summary>The barista display.</summary>
    public HttpClient Kds { get; }

    public Guid ManagerId { get; private set; }

    public Guid DeviceId { get; } = Guid.CreateVersion7();

    public Guid TerminalId { get; private set; }

    public Guid DrawerId { get; private set; }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public Guid Item(string name) => _items[name];

    public static async Task<E2EShop> OpenAsync(DistributedApplication app, string name)
    {
        var shop = new E2EShop(app, Guid.CreateVersion7());
        try
        {
            await shop.SetUpAsync(name);
            return shop;
        }
        catch
        {
            shop.Dispose();
            throw;
        }
    }

    private async Task SetUpAsync(string name)
    {
        Authorize(Owner, await TokenAsync(Owner, ["Owner"], objectId: null));
        await SendAsync(Owner, HttpMethod.Post, "/api/catalog/stores", new
        {
            id = StoreId,
            name,
            addressLine1 = "1 Test St",
            city = "New York",
            state = "NY",
            postalCode = "10001",
            timeZone = "America/New_York",
            currency = "USD",
            taxJurisdiction = "NY-NYC",
            cashMaxBill = 100m,
            cashRoundingIncrement = 0.05m,
            businessDayStartsAt = "04:00",
        });

        // The API only adds rates from a future date (past and today's rates are history), so the shop "opened" on
        // 1 January like the seeded Manhattan shop: the rate goes into the table, and the tax rules below publish both.
        await using (var db = new NpgsqlConnection(await App.GetConnectionStringAsync("coffeeshop", Ct)))
        {
            await db.OpenAsync(Ct);
            await using var insert = new NpgsqlCommand("INSERT INTO catalog.store_tax_rates (store_id, effective_from, rate) VALUES ($1, $2, $3)", db)
            {
                Parameters = { new() { Value = StoreId }, new() { Value = new DateOnly(2026, 1, 1) }, new() { Value = TaxRate } },
            };
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await SendAsync(Owner, HttpMethod.Put, $"/api/catalog/stores/{StoreId}/tax-rules", new
        {
            rules = Rules.Select(r => new { taxCategory = r.Category, consumptionMode = r.Mode, taxable = r.Taxable }),
        });

        var categoryId = Guid.CreateVersion7();
        await SendAsync(Owner, HttpMethod.Post, "/api/catalog/admin/categories", new { id = categoryId, name = "Coffee" });
        foreach (var (item, price) in Menu)
        {
            var created = await SendAsync(Owner, HttpMethod.Post, "/api/catalog/admin/items", new
            {
                categoryId,
                name = item,
                taxCategory = "PreparedFoodAndDrink",
                sizes = new[] { new { sizeCode = "M", name = "Medium", price } },
            });
            _items[item] = created.GetProperty("id").GetGuid();
        }

        ManagerId = (await SendAsync(Owner, HttpMethod.Post, "/api/catalog/staff", new { displayName = "Maria E2E", role = "Manager", pin = Pin }))
            .GetProperty("id").GetGuid();
        var reader = await SendAsync(Owner, HttpMethod.Post, "/api/payments/terminals", new { pspReaderId = $"tmr_fake_{StoreId:N}", label = "Counter" });
        TerminalId = reader.GetProperty("id").GetGuid();

        await SignInAsync();
        DrawerId = Guid.CreateVersion7();
        await SendAsync(Pos, HttpMethod.Post, "/api/payments/drawer-sessions", new { id = DrawerId, openingFloat = OpeningFloat });
    }

    /// <summary>
    /// The register signs in like the POS (the device account, then the manager's PIN) and the barista display with its
    /// device account. Again after a host restart: the development issuer's signing key lives in memory.
    /// </summary>
    public async Task SignInAsync()
    {
        Authorize(Owner, await TokenAsync(Owner, ["Owner"], objectId: null));
        Authorize(Pos, await TokenAsync(Pos, ["PosDevice"], DeviceId));
        Pos.DefaultRequestHeaders.Remove("X-Staff-Token");
        var session = await SendAsync(Pos, HttpMethod.Post, "/api/catalog/staff/pin-sessions", new { staffId = ManagerId, pin = Pin });
        Pos.DefaultRequestHeaders.Add("X-Staff-Token", session.GetProperty("staffToken").GetString());
        Authorize(Kds, await TokenAsync(Kds, ["KdsDevice"], KdsDeviceId));
    }

    public Guid KdsDeviceId { get; } = Guid.CreateVersion7();

    /// <summary>A line of an order: an item of <see cref="Menu"/> in size M.</summary>
    public object Line(string item, int quantity = 1, Guid? lineId = null) =>
        new { lineId = lineId ?? Guid.CreateVersion7(), menuItemId = Item(item), sizeCode = "M", quantity };

    /// <summary>
    /// Places an order once Ordering's copy of the menu and the store's tax rate have arrived over Kafka (the quote
    /// answers 409 or 503 until then, and a quote without the rate would be untaxed).
    /// </summary>
    public Task<JsonElement> PlaceAsync(string mode, params object[] lines) => PlaceAsync(customerId: null, mode, lines);

    /// <summary>Places an order for a loyalty customer the register looked up (T36).</summary>
    public Task<JsonElement> PlaceAsync(Guid? customerId, string mode, params object[] lines) => PlaceAsync(customerId, null, mode, lines);

    /// <summary>Places an order for a loyalty customer with a reward they reserved (T36).</summary>
    public Task<JsonElement> PlaceWithRewardAsync(Guid customerId, Guid loyaltyRedemptionId, string mode, params object[] lines) =>
        PlaceAsync(customerId, loyaltyRedemptionId, mode, lines);

    private async Task<JsonElement> PlaceAsync(Guid? customerId, Guid? loyaltyRedemptionId, string mode, object[] lines)
    {
        var body = new { orderId = Guid.CreateVersion7(), consumptionMode = mode, customerId, lines, loyaltyRedemptionId };
        await UntilAsync(async () =>
        {
            using var response = await Pos.PostAsJsonAsync("/api/ordering/orders/quote", body, Ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var quote = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            return quote.GetProperty("taxRate").GetDecimal() == TaxRate && quote.GetProperty("lines").GetArrayLength() == lines.Length ? quote : null;
        });
        using var placed = await Pos.PostAsJsonAsync("/api/ordering/orders", body, Ct);
        return await ReadAsync(placed, HttpStatusCode.Created);
    }

    /// <summary>Starts a card payment on the reader (retrying while the order is on its way to Payments) and waits for its outcome.</summary>
    public async Task<JsonElement> PayByCardAsync(Guid orderId)
    {
        var paymentId = Guid.CreateVersion7();
        await UntilAsync(async () =>
        {
            using var response = await Pos.PostAsJsonAsync("/api/payments/terminal-payments", new { paymentId, orderId, terminalId = TerminalId }, Ct);
            return response.StatusCode == HttpStatusCode.Conflict && response.Headers.RetryAfter is not null
                ? null
                : await ReadAsync(response, HttpStatusCode.Accepted);
        });
        return await UntilAsync(async () =>
        {
            var payment = await Pos.GetFromJsonAsync<JsonElement>($"/api/payments/payments/{paymentId}", Ct);
            return payment.GetProperty("status").GetString() is "Succeeded" or "Failed" ? payment : null;
        });
    }

    /// <summary>Takes cash on this register's drawer (retrying while the order is on its way to Payments).</summary>
    public async Task<JsonElement> PayCashAsync(Guid orderId, decimal tendered, decimal tip = 0m)
    {
        var paymentId = Guid.CreateVersion7();
        return await UntilAsync(async () =>
        {
            using var response = await Pos.PostAsJsonAsync("/api/payments/cash-payments", new { paymentId, orderId, amountTendered = tendered, tipAmount = tip }, Ct);
            return response.StatusCode == HttpStatusCode.Conflict && response.Headers.RetryAfter is not null
                ? null
                : await ReadAsync(response, HttpStatusCode.Created);
        });
    }

    public Task<JsonElement> OrderAsync(Guid orderId, string status, TimeSpan? wait = null) => UntilAsync(async () =>
    {
        var order = await Pos.GetFromJsonAsync<JsonElement>($"/api/ordering/orders/{orderId}", Ct);
        return order.GetProperty("status").GetString() == status ? order : null;
    }, wait);

    public Task<JsonElement> TicketAsync(Guid orderId, string? status = null, TimeSpan? wait = null) => UntilAsync(async () =>
    {
        var tickets = await Kds.GetFromJsonAsync<JsonElement>("/api/barista/tickets", Ct);
        return tickets.EnumerateArray()
            .Where(t => t.GetProperty("orderId").GetGuid() == orderId && (status is null || t.GetProperty("status").GetString() == status))
            .Select(t => (JsonElement?)t).FirstOrDefault();
    }, wait);

    /// <summary>The order's refunds once <paramref name="count"/> of them have settled (Succeeded or Failed).</summary>
    public Task<JsonElement> RefundsAsync(Guid orderId, int count = 1) => UntilAsync(async () =>
    {
        var refunds = await Pos.GetFromJsonAsync<JsonElement>($"/api/payments/refunds?orderId={orderId}", Ct);
        return refunds.GetArrayLength() == count && refunds.EnumerateArray().All(r => r.GetProperty("status").GetString() is "Succeeded" or "Failed")
            ? refunds
            : null;
    });

    public static async Task<JsonElement> SendAsync(HttpClient client, HttpMethod method, string path, object? body = null, HttpStatusCode? expected = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request, Ct);
        return await ReadAsync(response, expected);
    }

    /// <summary>The JSON body; fails with the status and problem when the answer is not <paramref name="expected"/> (any 2xx by default).</summary>
    public static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode? expected = null)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        var ok = expected is { } status ? response.StatusCode == status : response.IsSuccessStatusCode;
        Assert.True(ok, $"{response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery} answered {(int)response.StatusCode}: {text}");
        return text.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(text);
    }

    public static async Task<JsonElement> UntilAsync(Func<Task<JsonElement?>> probe, TimeSpan? wait = null)
    {
        var deadline = DateTime.UtcNow + (wait ?? Wait);
        while (true)
        {
            if (await probe() is { } value)
            {
                return value;
            }

            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("Condition not met in time.");
            }

            await Task.Delay(200, Ct);
        }
    }

    /// <summary>A customer signed in to the customer app (the development issuer's token with the role Customer; no store).</summary>
    public async Task<HttpClient> CustomerAsync()
    {
        var client = App.CreateHttpClient("host");
        Authorize(client, await TokenAsync(client, CustomerRoles, objectId: null)); // the store in it is ignored for customers
        return client;
    }

    private async Task<string> TokenAsync(HttpClient client, string[] roles, Guid? objectId)
    {
        using var response = await client.PostAsJsonAsync("/dev/token", new { roles, storeId = StoreId, objectId }, Ct);
        return (await ReadAsync(response)).GetProperty("accessToken").GetString()!;
    }

    private static void Authorize(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    public void Dispose()
    {
        Owner.Dispose();
        Pos.Dispose();
        Kds.Dispose();
    }
}
